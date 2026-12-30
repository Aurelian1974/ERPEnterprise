using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Behaviors;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Intakes;

// Coada „Imobilizari de preluat” (02.15 M2 3.3, pasul M2.4; ecranul m2-03): liniile de imobilizare ale facturilor de furnizor validate (A5, NonStockAssetKind 1 si 2),
// cu ramasul pe grupul de consum (ASSET_IN, CIP_IN) din legaturile Nucleului; generarea in masa a intrarilor MFI-FF (o intrare pe factura, o fisa pe bucata) si
// „Nu e imobilizare”. Precizare M2.4: coada nu e o vedere fa peste tabelele purch (schemele raman ale modulelor, P3), ci contractul IAssetPurchaseLineReader plus
// disponibilul din core.DocumentLink.

/// <summary>
/// O linie din coada (m2-03). Kind: 1 mijloc fix (ASSET_IN, MFI-FF), 2 investitie in curs (CIP_IN, INC-FF, M2.5). Valorile in lei: ValueRon = netul plus TVA-ul
/// nedeductibil al liniei intregi; UnitValueRon = valoarea pe bucata; RemainingQty = bucatile neluate inca (ciornele le rezerva). Pe linia de NIR (M2.4b,
/// SourceDocumentType = Purchasing.GoodsReceipt, MFI-NIR): InvoiceId e NIR-ul, ValueRon netul NIR-ului plus diferentele de pret ale facturilor. Propunerea: grupa si clasa
/// din profilul de imobilizare al articolului.
/// </summary>
public sealed record PendingAssetIntakeDto(long InvoiceId, string InvoiceNumber, DateOnly InvoiceDate, int PartnerId, string PartnerName, long LineId, short LineNumber,
    byte Kind, int ItemId, int ItemVariantId, string VariantCode, string VariantName, string Qty, string RemainingQty, string NetAmountRon,
    string NonDeductibleVatRon, string ValueRon, string UnitValueRon, int? CostCenterId, int? ProjectId, int AgeDays,
    string SourceDocumentType = FixedAssetBehaviors.SupplierInvoice, int? ProposedAssetGroupId = null, int? ProposedClassificationId = null);

/// <summary>
/// O linie de factura de preluat ca fise: cate bucati (de regula tot ramasul din coada), grupa si, optional, clasa, denumirea, locul, responsabilul, seriile (cate una pe bucata),
/// regimurile (lipsind, cele ale grupei).
/// </summary>
public sealed record PendingAssetLineInput(long InvoiceId, long InvoiceLineId, int Pieces, int AssetGroupId, int? ClassificationId = null, string? Name = null,
    int? LocationId = null, int? ResponsibleEmployeeId = null, int? CostCenterId = null, int? DepartmentId = null, IReadOnlyList<string>? SerialNumbers = null,
    short? ManufactureYear = null, DateOnly? WarrantyUntil = null, string? Notes = null, IReadOnlyList<AssetIntakeBookInput>? Books = null);

/// <summary>Intrarile generate (ciorne), cate una pe factura.</summary>
public sealed record GeneratedIntakes(IReadOnlyList<SavedIntake> Intakes);

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeCreate)]
public sealed record GetPendingAssetIntakes(byte? Kind = null) : IQuery<IReadOnlyList<PendingAssetIntakeDto>>;

/// <summary>
/// „Genereaza fise” (M2 3.3): pe liniile alese, cate o ciorna de intrare MFI-FF pe factura, cu o fisa pe bucata si legaturile ASSET_IN in ciorna (rezerva ramasul;
/// a doua generare pe aceeasi linie primeste 50045). Bucatile sunt intregi; valoarea liniei se imparte pe bucati, diferenta pe prima. SourceDocumentType: factura
/// (implicit, MFI-FF) sau NIR-ul (Purchasing.GoodsReceipt, MFI-NIR, M2.4b); InvoiceId / InvoiceLineId din linii sunt atunci NIR-ul si linia lui.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeCreate)]
[Audited("FixedAssets.AssetIntake.GenerateFromInvoices")]
public sealed record GenerateAssetIntakesFromInvoices(int TransactionTypeId, IReadOnlyList<PendingAssetLineInput> Lines, DateOnly? DocumentDate = null,
    bool CommissionImmediately = false, string? SourceDocumentType = null)
    : ICommand<GeneratedIntakes>, IGenerateFromSources
{
    /// <summary>Calculate din linii, ca validarea comuna sa verifice exact ce foloseste handler-ul; explicite, deci clientul nu le poate trimite (R111).</summary>
    IReadOnlyList<GenerationPick> IGenerateFromSources.Picks =>
        [.. Lines.Select(l => new GenerationPick(SourceDocumentType ?? FixedAssetBehaviors.SupplierInvoice, l.InvoiceId, l.InvoiceLineId, l.Pieces, null, null))];
}

/// <summary>„Nu e imobilizare” (M2 3.3): linia de mijloc fix nepreluata trece, cu motivul, pe cheltuiala (A5, ImobilizareReincadrata).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeCreate)]
[Audited("FixedAssets.AssetIntake.ReleasePurchaseLine")]
public sealed record ReleasePendingAssetLine(long InvoiceId, long InvoiceLineId, string Reason) : ICommand<bool>;

internal sealed class GenerateAssetIntakesFromInvoicesValidator : AbstractValidator<GenerateAssetIntakesFromInvoices>
{
    public GenerateAssetIntakesFromInvoicesValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        RuleFor(x => x.Lines).NotEmpty().WithName("lines").WithMessage("Alegeți cel puțin o linie din coadă.");
        RuleFor(x => x.Lines).Must(l => l is null || l.Select(x => x.InvoiceLineId).Distinct().Count() == l.Count).WithName("lines")
            .WithMessage("O linie a facturii apare de două ori.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.AssetGroupId).GreaterThan(0).WithMessage("Alegeți grupa.");
            l.RuleFor(x => x.Pieces).InclusiveBetween(1, 500).WithMessage("Numărul de bucăți este între 1 și 500.");
            l.RuleFor(x => x.Name).MaximumLength(200).WithMessage("Denumirea are cel mult 200 de caractere.");
            l.RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("Observațiile au cel mult 1000 de caractere.");
            l.RuleForEach(x => x.SerialNumbers).NotEmpty().MaximumLength(100).WithMessage("Seria are între 1 și 100 de caractere.");
        }).OverridePropertyName("lines");
    }
}

internal sealed class ReleasePendingAssetLineValidator : AbstractValidator<ReleasePendingAssetLine>
{
    public ReleasePendingAssetLineValidator() =>
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).WithName("reason").WithMessage("Motivul este obligatoriu (cel mult 500 de caractere).");
}

internal sealed class GetPendingAssetIntakesHandler(IAssetPurchaseLineReader purchases, IDocumentLinkService links, IItemAssetProfileStore profiles,
    ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetPendingAssetIntakes, IReadOnlyList<PendingAssetIntakeDto>>
{
    public async Task<IReadOnlyList<PendingAssetIntakeDto>> Handle(GetPendingAssetIntakes request, CancellationToken cancellationToken)
    {
        // Liniile facturilor (MFI-FF) si ale NIR-urilor (MFI-NIR, doar mijloace fixe), ordonate dupa data documentului.
        var lines = (await purchases.ListAsync(context.CompanyId, null, cancellationToken).ConfigureAwait(false))
            .Concat(await purchases.ListReceiptLinesAsync(context.CompanyId, null, cancellationToken).ConfigureAwait(false))
            .Where(l => request.Kind is null || l.NonStockAssetKind == request.Kind).ToList();
        var remaining = await PendingLines.RemainingAsync(links, lines, cancellationToken).ConfigureAwait(false);
        var open = lines.Where(l => remaining[PendingLines.Id(l)] > 0m && PendingLines.HasWork(l)).OrderBy(l => l.DocumentDate).ThenBy(l => l.InvoiceId).ThenBy(l => l.LineNumber).ToList();
        var byItem = open.Count == 0
            ? []
            : (await profiles.ListAsync(context.CompanyId, [.. open.Select(l => l.ItemId).Distinct()], cancellationToken).ConfigureAwait(false)).ToDictionary(p => p.ItemId);
        var today = BusinessDay.Today(time);
        return [.. open.Select(l =>
        {
            var receipt = l.DocumentType == FixedAssetBehaviors.GoodsReceipt;
            var profile = byItem.GetValueOrDefault(l.ItemId);
            return new PendingAssetIntakeDto(l.InvoiceId, l.Number, l.DocumentDate, l.PartnerId, l.PartnerName, l.LineId, l.LineNumber, l.NonStockAssetKind, l.ItemId,
                l.ItemVariantId, l.VariantCode, l.VariantName, FaAmounts.Qty(l.QtyBase), FaAmounts.Qty(remaining[PendingLines.Id(l)]), FaAmounts.Money(l.NetAmountRon),
                FaAmounts.Money(receipt ? 0m : l.ValueRon - l.NetAmountRon), FaAmounts.Money(l.ValueRon),
                FaAmounts.Money(l.QtyBase == 0m ? l.ValueRon : l.ValueRon / l.QtyBase), l.CostCenterId, l.ProjectId,
                today.DayNumber - l.DocumentDate.DayNumber, l.DocumentType, profile?.AssetGroupId, profile?.ClassificationId);
        })];
    }
}

/// <summary>Ramasul liniilor de imobilizare pe grupul lor de consum (ASSET_IN sau CIP_IN), din legaturile in ciorna si active; cheia = documentul sursa si linia.</summary>
internal static class PendingLines
{
    public static (string DocumentType, long LineId) Id(AssetPurchaseLineDto line) => (line.DocumentType, line.LineId);

    /// <summary>
    /// Linia de investitie fara valoare (reducere de pret pe toata suma, R214) nu mai are cost de preluat, deci nu asteapta nimic; mijlocul fix da si atunci, la valoarea 0,
    /// cate o fisa pe bucata.
    /// </summary>
    public static bool HasWork(AssetPurchaseLineDto line) => line.NonStockAssetKind != 2 || line.ValueRon != 0m;

    public static SourceLineKey Key(AssetPurchaseLineDto line) => new(PurchaseDocumentTypes.Module, line.DocumentType, line.InvoiceId, line.LineId,
        line.NonStockAssetKind == 2 ? FixedAssetConsumptionGroups.CipIn : FixedAssetConsumptionGroups.AssetIn);

    public static async Task<Dictionary<(string DocumentType, long LineId), decimal>> RemainingAsync(IDocumentLinkService links, IReadOnlyList<AssetPurchaseLineDto> lines,
        CancellationToken ct)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        var available = await links.GetAvailableAsync([.. lines.Select(Key)], ct).ConfigureAwait(false);
        return lines.ToDictionary(Id, l => available.FirstOrDefault(a => a.Line.DocumentType == l.DocumentType && a.Line.LineId == l.LineId)?.Available ?? 0m);
    }
}

internal sealed class GenerateAssetIntakesFromInvoicesHandler(IAssetIntakeStore store, IFixedAssetConfigurationStore config, IntakeLineBuilder lineBuilder,
    IAssetPurchaseLineReader purchases, IDocumentLinkService links, ITransactionTypeService transactions, IPrecisionService precision, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<GenerateAssetIntakesFromInvoices, GeneratedIntakes>
{
    public async Task<GeneratedIntakes> Handle(GenerateAssetIntakesFromInvoices request, CancellationToken cancellationToken)
    {
        // Tranzactia, sursele, starea facturii si disponibilul (50045) le-a verificat pipeline-ul (GenerateFromSourcesBehavior); aici: linia e de mijloc fix.
        var tx = await transactions.GetForCompanyAsync(request.TransactionTypeId, context.CompanyId, cancellationToken).ConfigureAwait(false);
        var sourceType = request.SourceDocumentType ?? FixedAssetBehaviors.SupplierInvoice;
        if (tx.DocumentType != FixedAssetDocumentTypes.AssetIntake || IntakeOperations.PurchaseSourceOf(tx.Behavior) != sourceType)
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.TransactionNotSupported, sourceType == FixedAssetBehaviors.GoodsReceipt
                ? $"Tranzacția {tx.Code} nu este o intrare din NIR."
                : $"Tranzacția {tx.Code} nu este o intrare din factura de furnizor.");
        }

        // Sursele se blocheaza inaintea citirii valorilor: o nota de credit validata intre timp pe aceeasi linie ar schimba valoarea de preluat (R214).
        await links.LockSourcesAsync(request.Lines.Select(l => (sourceType, l.InvoiceId)), cancellationToken).ConfigureAwait(false);
        var receipt = sourceType == FixedAssetBehaviors.GoodsReceipt;
        var lineIds = request.Lines.Select(l => l.InvoiceLineId).ToList();
        var purchaseLines = (receipt
                ? await purchases.ListReceiptLinesAsync(context.CompanyId, lineIds, cancellationToken).ConfigureAwait(false)
                : await purchases.ListAsync(context.CompanyId, lineIds, cancellationToken).ConfigureAwait(false))
            .ToDictionary(l => l.LineId);
        var mode = await IntakeRules.ModeAsync(config, context.CompanyId, tx, cancellationToken).ConfigureAwait(false);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        decimal Round(decimal v) => precision.RoundAmount(v, info);

        var saved = new List<SavedIntake>();
        foreach (var invoice in request.Lines.GroupBy(l => l.InvoiceId))
        {
            var inputs = new List<AssetIntakeLineInput>();
            var sources = new List<IntakeLineSource?>();
            AssetPurchaseLineDto? first = null;
            foreach (var pick in invoice)
            {
                if (!purchaseLines.TryGetValue(pick.InvoiceLineId, out var line) || line.InvoiceId != pick.InvoiceId || line.NonStockAssetKind != 1)
                {
                    throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid, receipt
                        ? "Linia aleasă nu este o linie de mijloc fix a unui NIR validat (coada „Imobilizări de preluat”)."
                        : "Linia aleasă nu este o linie de mijloc fix a unei facturi validate (coada „Imobilizări de preluat”).");
                }

                first ??= line;
                var pieces = pick.Pieces;
                if (line.QtyBase != decimal.Truncate(line.QtyBase))
                {
                    throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid,
                        $"Linia {line.LineNumber} a facturii {line.Number} nu are o cantitate întreagă de preluat: o fișă este o bucată.");
                }

                if (pick.SerialNumbers is { Count: > 0 } serials && serials.Count != pieces)
                {
                    throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid, $"Linia {line.LineNumber} a facturii {line.Number}: dați câte o serie pe fiecare bucată ({pieces}).");
                }

                // Valoarea bucatilor luate acum: partea lor din linie; bucatile se desfac apoi cu diferenta de rotunjire pe prima. Pe NIR (M2.4b) toata valoarea
                // (netul plus diferentele de pret ale facturilor) e valoare de intrare: TVA-ul NIR-ului e deductibil.
                var net = Round((receipt ? line.ValueRon : line.NetAmountRon) * pieces / line.QtyBase);
                var vat = receipt ? 0m : Round((line.ValueRon - line.NetAmountRon) * pieces / line.QtyBase);
                var values = RegisterRules.SplitValue(net, pieces, Round);
                var vats = RegisterRules.SplitValue(vat, pieces, Round);
                for (var piece = 0; piece < pieces; piece++)
                {
                    inputs.Add(new AssetIntakeLineInput(string.IsNullOrWhiteSpace(pick.Name) ? line.VariantName : pick.Name.Trim(), pick.AssetGroupId, pick.ClassificationId,
                        values[piece], 1, vats[piece], 0m, line.ItemId, line.ItemVariantId, pick.LocationId, pick.ResponsibleEmployeeId,
                        pick.CostCenterId ?? line.CostCenterId, pick.DepartmentId, pick.SerialNumbers?[piece], pick.ManufactureYear, pick.WarrantyUntil, null,
                        line.PartnerId, pick.Notes, pick.Books));
                    sources.Add(new IntakeLineSource(line.DocumentType, line.InvoiceId, line.LineId));
                }
            }

            var date = request.DocumentDate ?? first!.DocumentDate;
            var lines = await lineBuilder.BuildAsync(inputs, sources, cancellationToken).ConfigureAwait(false);
            var record = new AssetIntakeRecord(null, context.CompanyId, tx.Id, date, date, mode, first!.PartnerId, first.Number, null, null,
                request.CommissionImmediately, false, null, lines, null);
            var intake = await store.SaveAsync(record, context.UserId, cancellationToken).ConfigureAwait(false);
            var draft = await store.GetAsync(context.CompanyId, intake.Id, cancellationToken).ConfigureAwait(false) ?? throw IntakeRules.NotFound();
            var requests = draft.Lines.Select(l => new LinkRequest(PendingLines.Key(purchaseLines[l.SourceLineId!.Value]), l.Id, 1m, null, null)).ToList();
            await links.ConsumeAsync(context.CompanyId, IntakeRules.Ref(intake.Id), tx.Id, requests, LinkState.Draft, cancellationToken).ConfigureAwait(false);
            saved.Add(new SavedIntake(intake.Id, draft.RowVersion));
            audit.Describe("FixedAssets.AssetIntake", intake.Id, new { tx.Code, Invoice = first.Number, Assets = lines.Count, Total = lines.Sum(l => l.IntakeValue + l.NonDeductibleVat) });
        }

        return new GeneratedIntakes(saved);
    }
}

internal sealed class ReleasePendingAssetLineHandler(IAssetPurchaseLineRelease release, IAuditScope audit) : ICommandHandler<ReleasePendingAssetLine, bool>
{
    public async Task<bool> Handle(ReleasePendingAssetLine request, CancellationToken cancellationToken)
    {
        var reason = request.Reason.Trim();
        await release.ReleaseAsync(request.InvoiceId, request.InvoiceLineId, reason, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierInvoice", request.InvoiceId, new { request.InvoiceLineId, NotAnAsset = true, Reason = reason });
        return true;
    }
}
