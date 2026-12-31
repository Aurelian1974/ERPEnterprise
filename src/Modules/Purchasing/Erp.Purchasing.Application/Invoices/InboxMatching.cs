using Erp.Core.Contracts;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>
/// Potrivirea făcută de om pe una sau mai multe linii ale elementului (A1 4.3, A5 4.1, R312): articolul și UM-ul alese, și pe liniile deja potrivite (corectare).
/// <c>Remember</c> ține minte alegerea pentru furnizor: după codul sau denumirea fiecărei linii ori, cu <c>Pattern</c>, ca regulă pe denumire cu centrul de cost și proiectul
/// date, care trec și pe linii; fără tipar, liniile le păstrează pe ale lor. Regula cere dreptul Purch.SupplierItem.Manage, ca în catalogul furnizorului.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InboxProcess)]
[Audited("Purch.Inbox.MatchLines")]
public sealed record MatchInboxLines(long ItemId, IReadOnlyList<long> LineIds, int ItemVariantId, int? UomId, bool Remember, string? Pattern = null, int? CostCenterId = null,
    int? ProjectId = null) : ICommand<InboxItemDetail>;

internal sealed class MatchInboxLinesValidator : AbstractValidator<MatchInboxLines>
{
    public MatchInboxLinesValidator()
    {
        RuleFor(x => x.LineIds).NotEmpty().WithMessage("Alegeți cel puțin o linie.");
        RuleFor(x => x.ItemVariantId).GreaterThan(0).WithMessage("Alegeți articolul.");
        RuleFor(x => x.Pattern).MaximumLength(300).WithMessage("Tiparul are cel mult 300 de caractere.");
        RuleFor(x => x.Pattern).Must(p => SupplierMatcher.Normalize(p).Any(c => c != '*')).When(x => x.Pattern is not null)
            .WithMessage("Tiparul trebuie să conțină și text, nu doar *.");
        RuleFor(x => x.Pattern).Null().When(x => !x.Remember).WithMessage("Tiparul se folosește numai cu „Ține minte pentru acest furnizor”.");
        RuleFor(x => x.CostCenterId).Null().When(x => x.Pattern is null).WithMessage("Centrul de cost se ține minte numai cu un tipar de denumire.");
        RuleFor(x => x.ProjectId).Null().When(x => x.Pattern is null).WithMessage("Proiectul se ține minte numai cu un tipar de denumire.");
    }
}

internal sealed class MatchInboxLinesHandler(IEInvoiceInboxStore store, InboxProcessor processor, ISupplierCatalog catalog, IPurchaseOrderStore orders, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<MatchInboxLines, InboxItemDetail>
{
    public async Task<InboxItemDetail> Handle(MatchInboxLines request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var item = await store.GetForUpdateAsync(companyId, request.ItemId, cancellationToken).ConfigureAwait(false) ?? throw InboxProcessor.NotFound();
        var chosen = item.Lines.Where(l => request.LineIds.Contains(l.Id)).ToList();
        if (chosen.Count != request.LineIds.Distinct().Count())
        {
            throw InboxProcessor.NotFound();
        }

        if (item.Header.PartnerId is not { } partnerId)
        {
            throw new ErpException(ErpErrorKind.Conflict, InboxErrorCodes.PartnerUnknown, "Furnizorul elementului nu există încă; creați întâi partenerul.");
        }

        if (request.Pattern is { } text)
        {
            EnsurePattern(text, chosen);
        }

        var data = await orders.LoadLineDataAsync(companyId, partnerId, [new OrderItemKey(request.ItemVariantId, request.UomId)], cancellationToken).ConfigureAwait(false);
        var info = data.Items.FirstOrDefault(i => i.ItemVariantId == request.ItemVariantId && i.FactorToBase is > 0m)
            ?? throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "Unitatea de măsură nu face parte din setul articolului.");
        if (!info.IsActive)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "Articolul ales este inactiv; alegeți alt articol.");
        }

        var lines = chosen.Select(l => new InboxLineMatch(l.Id, request.ItemVariantId, info.UomId, null, (byte)MatchConfidence.Certain, null, null, null,
            request.Pattern is null ? l.CostCenterId : request.CostCenterId, request.Pattern is null ? l.ProjectId : request.ProjectId)).ToList();
        await store.SaveMatchAsync(companyId, item.Header.Id, partnerId, item.Header.Status, lines, context.UserId, cancellationToken).ConfigureAwait(false);

        if (request.Remember)
        {
            var incoming = chosen.Select(l => InboxProcessor.Incoming(item, l)).ToList();
            await catalog.RememberAsync(companyId, partnerId, incoming, new MatchMemory(request.ItemVariantId, info.UomId, request.Pattern, request.CostCenterId, request.ProjectId),
                cancellationToken).ConfigureAwait(false);
            await EnsureKeptAsync(partnerId, chosen, incoming, request, info.UomId, cancellationToken).ConfigureAwait(false);
        }

        audit.Describe("Purch.Inbox", item.Header.Id, new
        {
            Lines = chosen.Select(l => l.LineNo), request.ItemVariantId, info.UomId, request.Remember, request.Pattern, request.CostCenterId, request.ProjectId,
        });
        return await processor.ProcessAsync(item.Header.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Regula pe denumire cere dreptul catalogului și trebuie să prindă toate liniile alese, altfel ar rămâne linii neacoperite fără să se vadă.</summary>
    private void EnsurePattern(string text, IReadOnlyList<InboxLineDto> chosen)
    {
        if (!context.HasPermission(PurchasingPermissions.SupplierItemManage))
        {
            throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, "Regula pe denumire cere dreptul Purch.SupplierItem.Manage.");
        }

        var pattern = SupplierMatcher.Normalize(text);
        if (chosen.FirstOrDefault(l => !SupplierMatcher.WildcardMatch(pattern, SupplierMatcher.Normalize(l.Name))) is { } missed)
        {
            throw new ErpValidationException(new Dictionary<string, string[]>
            {
                ["pattern"] = [$"Tiparul nu prinde denumirea de pe linia {missed.LineNo}: „{missed.Name}”."],
            });
        }
    }

    /// <summary>
    /// Ce s-a ținut minte trebuie să aducă data viitoare același articol, același UM și, cu tipar, centrul de cost și proiectul regulii: dacă alt pas al potrivirii câștigă în
    /// continuare, operația se refuză cu motivul, altfel factura următoare ar veni „sigur” altfel decât s-a ales.
    /// </summary>
    private async Task EnsureKeptAsync(int partnerId, IReadOnlyList<InboxLineDto> chosen, IReadOnlyList<IncomingLine> incoming, MatchInboxLines request, int uomId, CancellationToken ct)
    {
        var found = await catalog.MatchAsync(context.CompanyId, partnerId, incoming, ct).ConfigureAwait(false);
        var units = await processor.ExpenseUnitsAsync(partnerId, found.Select(f => (f.ItemVariantId, f.UomId)), ct).ConfigureAwait(false);
        for (var i = 0; i < found.Count; i++)
        {
            var f = found[i];
            var isSameItem = f.Confidence == MatchConfidence.Certain && f.ItemVariantId == request.ItemVariantId;
            var hasTargets = request.Pattern is null || (f.SuggestedCostCenterId == request.CostCenterId && f.SuggestedProjectId == request.ProjectId);
            var unit = f.ItemVariantId is { } variant && units.TryGetValue(new OrderItemKey(variant, f.UomId), out var expense) ? expense : f.UomId;
            if (isSameItem && unit == uomId && hasTargets)
            {
                continue;
            }

            var reason = (isSameItem, unit == uomId, f.Step) switch
            {
                (true, false, _) => "unitatea de măsură a furnizorului duce la altă unitate decât cea aleasă (Catalog furnizor › Unități de măsură)",
                (true, true, MatchStep.NameRule) => "denumirea e prinsă de altă regulă, cu alt centru de cost sau proiect, care se aplică înainte",
                (true, true, _) => "linia e prinsă înaintea regulii, după cod sau codul de bare, fără centrul de cost și proiectul ei",
                _ => OtherItemReason(f.Step),
            };
            throw new ErpException(ErpErrorKind.Conflict, InboxErrorCodes.MatchNotKept,
                $"Potrivirea liniei {chosen[i].LineNo} nu se poate ține minte: {reason}. Corectați catalogul furnizorului sau debifați „Ține minte”.");
        }
    }

    private static string OtherItemReason(MatchStep? step) => step switch
    {
        MatchStep.BuyerCode => "furnizorul trimite pe linie codul altui articol al nostru",
        MatchStep.Gtin => "codul de bare de pe linie aparține altui articol",
        MatchStep.SupplierCodeAndUom or MatchStep.SupplierCode => "codul furnizorului e legat în catalog de alt articol",
        MatchStep.NameRule => "denumirea e prinsă de altă regulă, care se aplică înainte; țineți minte un tipar mai precis sau corectați regula",
        MatchStep.CatalogName => "denumirea e legată în catalog de alt articol",
        _ => "codul sau denumirea liniei nu duc în catalog la un singur articol",
    };
}
