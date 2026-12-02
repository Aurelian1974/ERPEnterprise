using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Prices;

/// <summary>Starile unei liste de preturi (A1 3.6).</summary>
public static class PriceListStatus
{
    public const byte Draft = 1;
    public const byte Active = 2;
    public const byte Expired = 3;
    public const byte Replaced = 4;
}

public sealed record PriceListRow(int Id, int PartnerId, string PartnerName, string Code, string Name, string CurrencyCode, bool PricesIncludeVat,
    DateOnly ValidFrom, DateOnly? ValidTo, int? SourceQuotationId, byte Status, string? Notes, int LineCount, byte[] RowVersion);

public sealed record PriceListLineDto(int Id, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal MinQty,
    decimal UnitPrice, decimal DiscountPct, DateOnly? ValidFrom, DateOnly? ValidTo);

public sealed record PriceListDetail(PriceListRow Header, IReadOnlyList<PriceListLineDto> Lines);

/// <summary>O linie de salvat intr-o lista de preturi; perioada proprie (ValidFrom/ValidTo) e pentru promotii.</summary>
public sealed record PriceLineInput(int ItemVariantId, int UomId, decimal MinQty, decimal UnitPrice, decimal DiscountPct, DateOnly? ValidFrom, DateOnly? ValidTo);

/// <summary>Rezultatul activarii sau inchiderii unei liste: datele evenimentului si cate liste vechi au fost inlocuite.</summary>
public sealed record PriceListChange(int PriceListId, int PartnerId, string CurrencyCode, DateOnly ValidFrom, DateOnly? ValidTo, int LineCount, int ReplacedLists,
    byte[] RowVersion);

// Datele propunerii de pret, incarcate dintr-o singura cursa (purch.usp_SupplierPrice_Load) si folosite de logica pura SupplierPriceSelector.
public sealed record PriceListLineData(int PriceListId, string CurrencyCode, bool PricesIncludeVat, DateOnly ListValidFrom, int ItemVariantId, int UomId,
    decimal MinQty, decimal UnitPrice, decimal DiscountPct, DateOnly? LineValidFrom);

public sealed record ItemUomData(int ItemVariantId, int UomId, decimal FactorToBase, decimal? VatPercent);

public sealed record LastPriceData(int ItemVariantId, int UomId, decimal LastPrice, string CurrencyCode, DateOnly PurchaseDate);

public sealed record SupplierPriceData(IReadOnlyList<PriceListLineData> ListLines, IReadOnlyList<ItemUomData> Uoms, IReadOnlyList<LastPriceData> LastPrices);

/// <summary>Codurile din fisierele de import, rezolvate in identificatori (purch.usp_SupplierImport_Resolve).</summary>
public sealed record ImportPartner(int Id, string Code, bool IsSupplier, bool IsActive);

public sealed record ImportVariant(int Id, string Code, int ItemId, bool IsActive);

public sealed record ImportUom(int Id, string Code);

public sealed record ImportVariantUom(int ItemVariantId, int UomId);

public sealed record ImportLookups(IReadOnlyList<ImportPartner> Partners, IReadOnlyList<ImportVariant> Variants, IReadOnlyList<ImportUom> Uoms,
    IReadOnlyList<ImportVariantUom> VariantUoms);

public interface ISupplierPriceStore
{
    Task<IReadOnlyList<PriceListRow>> ListAsync(int companyId, int? partnerId, byte? status, CancellationToken ct);

    Task<PriceListDetail?> GetAsync(int companyId, int id, CancellationToken ct);

    Task<PurchasingSaved> SaveAsync(int companyId, SaveSupplierPriceList list, int userId, CancellationToken ct);

    Task<PriceListChange> ActivateAsync(int companyId, int id, int userId, CancellationToken ct);

    Task<PriceListChange> CloseAsync(int companyId, int id, DateOnly closedOn, int userId, CancellationToken ct);

    Task DeleteAsync(int companyId, int id, CancellationToken ct);

    /// <summary>Inchide listele active ale partenerului care nu mai e furnizor activ (ciornele raman); intoarce cate au fost atinse.</summary>
    Task<int> DeactivateForPartnerAsync(int partnerId, int userId, CancellationToken ct);

    Task<SupplierPriceData> LoadPriceDataAsync(int companyId, int partnerId, DateOnly date, IReadOnlyCollection<int> itemVariantIds, CancellationToken ct);

    Task<ImportLookups> ResolveImportAsync(IReadOnlyCollection<string> partnerCodes, IReadOnlyCollection<string> variantCodes, IReadOnlyCollection<string> uomCodes,
        CancellationToken ct);
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PriceListView)]
public sealed record GetSupplierPriceLists(int? PartnerId = null, byte? Status = null) : IQuery<IReadOnlyList<PriceListRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PriceListView)]
public sealed record GetSupplierPriceList(int Id) : IQuery<PriceListDetail>;

/// <summary>
/// Salveaza (Id gol = nou) o lista de preturi in stare de ciorna, cu toate liniile ei. Pragurile sunt unice pe varianta si UM (53006); UM-ul trebuie sa fie
/// din setul articolului (53005); doar ciorna se modifica (53016).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PriceListManage)]
[Audited("Purch.SupplierPriceList.Save")]
public sealed record SaveSupplierPriceList(int? Id, int PartnerId, string Code, string Name, string CurrencyCode, bool PricesIncludeVat, DateOnly ValidFrom,
    DateOnly? ValidTo, int? SourceQuotationId, string? Notes, IReadOnlyList<PriceLineInput> Lines, byte[]? RowVersion) : ICommand<PurchasingSaved>;

/// <summary>
/// Activeaza o ciorna. Lista veche a furnizorului, in aceeasi moneda, care acopera aceeasi variante si praguri si a inceput inainte, e inlocuita:
/// ValidTo = ziua dinainte. Orice alta suprapunere: 53004.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PriceListManage)]
[Audited("Purch.SupplierPriceList.Activate")]
public sealed record ActivateSupplierPriceList(int Id) : ICommand<PriceListChange>;

/// <summary>Inchide o lista activa la o data (expirare); lista ramane valabila pentru datele pana la ea.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PriceListManage)]
[Audited("Purch.SupplierPriceList.Close")]
public sealed record CloseSupplierPriceList(int Id, DateOnly ClosedOn) : ICommand<PriceListChange>;

/// <summary>Sterge o lista in stare de ciorna.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PriceListManage)]
[Audited("Purch.SupplierPriceList.Delete")]
public sealed record DeleteSupplierPriceList(int Id) : ICommand<bool>;

/// <summary>Pretul propus pe liniile unei comenzi (A1 3.6), in ordinea liniilor; null = fara pret.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PriceListView)]
public sealed record ProposeSupplierPrices(int PartnerId, DateOnly Date, string CurrencyCode, IReadOnlyList<PriceRequestLine> Lines) : IQuery<IReadOnlyList<ProposedPrice?>>;

public sealed record PriceRequestLine(int ItemVariantId, int UomId, decimal Qty);

internal sealed class SaveSupplierPriceListValidator : AbstractValidator<SaveSupplierPriceList>
{
    public SaveSupplierPriceListValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți furnizorul.");
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30).WithMessage("Codul listei este obligatoriu (cel mult 30 de caractere).");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200).WithMessage("Denumirea listei este obligatorie (cel mult 200 de caractere).");
        RuleFor(x => x.CurrencyCode).Length(3).WithMessage("Moneda are trei litere.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("Observațiile au cel mult 1000 de caractere.");
        RuleFor(x => x).Must(x => x.ValidTo is null || x.ValidTo >= x.ValidFrom).WithMessage("Sfârșitul valabilității nu poate fi înaintea începutului.")
            .OverridePropertyName("ValidTo");
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Lista trebuie să aibă cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ItemVariantId).GreaterThan(0).WithMessage("Alegeți varianta articolului.");
            line.RuleFor(l => l.UomId).GreaterThan(0).WithMessage("Alegeți unitatea de măsură.");
            line.RuleFor(l => l.MinQty).GreaterThanOrEqualTo(0m).WithMessage("Pragul nu poate fi negativ.");
            line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).WithMessage("Prețul nu poate fi negativ.");
            line.RuleFor(l => l.DiscountPct).InclusiveBetween(0m, 100m).WithMessage("Reducerea este între 0 și 100%.");
            line.RuleFor(l => l).Must(l => l.ValidTo is null || l.ValidFrom is null || l.ValidTo >= l.ValidFrom)
                .WithMessage("Perioada liniei nu este validă.").OverridePropertyName("ValidTo");
        });
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class ProposeSupplierPricesValidator : AbstractValidator<ProposeSupplierPrices>
{
    public ProposeSupplierPricesValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți furnizorul.");
        RuleFor(x => x.CurrencyCode).Length(3).WithMessage("Moneda are trei litere.");
        RuleFor(x => x.Lines).NotNull().WithMessage("Lipsesc liniile.");
    }
}

internal sealed class GetSupplierPriceListsHandler(ISupplierPriceStore store, ICurrentContext context) : IQueryHandler<GetSupplierPriceLists, IReadOnlyList<PriceListRow>>
{
    public Task<IReadOnlyList<PriceListRow>> Handle(GetSupplierPriceLists request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.PartnerId, request.Status, cancellationToken);
}

internal sealed class GetSupplierPriceListHandler(ISupplierPriceStore store, ICurrentContext context) : IQueryHandler<GetSupplierPriceList, PriceListDetail>
{
    public async Task<PriceListDetail> Handle(GetSupplierPriceList request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Lista de prețuri nu există.");
}

internal sealed class SaveSupplierPriceListHandler(ISupplierPriceStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveSupplierPriceList, PurchasingSaved>
{
    public async Task<PurchasingSaved> Handle(SaveSupplierPriceList request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveAsync(context.CompanyId, request with { CurrencyCode = request.CurrencyCode.ToUpperInvariant() }, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Purch.SupplierPriceList", saved.Id, new { request.PartnerId, request.Code, request.CurrencyCode, request.ValidFrom, request.ValidTo, Lines = request.Lines.Count });
        return saved;
    }
}

internal sealed class ActivateSupplierPriceListHandler(ISupplierPriceStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox)
    : ICommandHandler<ActivateSupplierPriceList, PriceListChange>
{
    public async Task<PriceListChange> Handle(ActivateSupplierPriceList request, CancellationToken cancellationToken)
    {
        var change = await store.ActivateAsync(context.CompanyId, request.Id, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierPriceList", request.Id, new { Activated = true, change.ReplacedLists });
        await outbox.EnqueueAsync(new PreturiFurnizorModificate(change.PartnerId, change.PriceListId, change.ValidFrom, change.ValidTo, change.CurrencyCode, change.LineCount)
            { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        return change;
    }
}

internal sealed class CloseSupplierPriceListHandler(ISupplierPriceStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox)
    : ICommandHandler<CloseSupplierPriceList, PriceListChange>
{
    public async Task<PriceListChange> Handle(CloseSupplierPriceList request, CancellationToken cancellationToken)
    {
        var change = await store.CloseAsync(context.CompanyId, request.Id, request.ClosedOn, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierPriceList", request.Id, new { Closed = true, request.ClosedOn });
        await outbox.EnqueueAsync(new PreturiFurnizorModificate(change.PartnerId, change.PriceListId, change.ValidFrom, change.ValidTo, change.CurrencyCode, change.LineCount)
            { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        return change;
    }
}

internal sealed class DeleteSupplierPriceListHandler(ISupplierPriceStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<DeleteSupplierPriceList, bool>
{
    public async Task<bool> Handle(DeleteSupplierPriceList request, CancellationToken cancellationToken)
    {
        await store.DeleteAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierPriceList", request.Id, new { Deleted = true });
        return true;
    }
}

internal sealed class ProposeSupplierPricesHandler(ISupplierPriceProvider provider, ICurrentContext context) : IQueryHandler<ProposeSupplierPrices, IReadOnlyList<ProposedPrice?>>
{
    public async Task<IReadOnlyList<ProposedPrice?>> Handle(ProposeSupplierPrices request, CancellationToken cancellationToken)
    {
        var proposed = await provider.ProposeAsync(context.CompanyId, request.PartnerId, request.Date, request.CurrencyCode.ToUpperInvariant(),
            [.. request.Lines.Select(l => (l.ItemVariantId, l.UomId, l.Qty))], cancellationToken).ConfigureAwait(false);
        return [.. request.Lines.Select((_, i) => proposed.TryGetValue(i, out var p) ? p : null)];
    }
}

/// <summary>
/// Logica pura a propunerii de pret (A1 3.6, ordinea 2–4): linia din lista valabila cu cel mai mare prag care nu depaseste cantitatea (comparat in UM de baza),
/// altfel ultimul pret de achizitie de la furnizor, altfel nimic. Ratele sunt lei pentru o unitate de moneda; o sursa a carei moneda nu are rata e sarita.
/// </summary>
public static class SupplierPriceSelector
{
    private const int Decimals = 6;

    public static ProposedPrice? Select(int itemVariantId, int uomId, decimal qty, string currency, SupplierPriceData data, IReadOnlyDictionary<string, decimal> rates)
    {
        var uoms = data.Uoms.Where(u => u.ItemVariantId == itemVariantId).ToDictionary(u => u.UomId);
        if (!uoms.TryGetValue(uomId, out var lineUom) || lineUom.FactorToBase <= 0)
        {
            return null;
        }

        var baseQty = qty * lineUom.FactorToBase;
        var best = data.ListLines.Where(l => l.ItemVariantId == itemVariantId)
            .Select(l => Candidate(l, uoms, lineUom, currency, baseQty, rates))
            .Where(c => c is not null).Select(c => c!)
            .OrderByDescending(c => c.ThresholdBase)
            .ThenByDescending(c => c.Line.CurrencyCode == currency)
            .ThenByDescending(c => c.Line.UomId == uomId)
            .ThenByDescending(c => c.Line.ListValidFrom)
            .ThenByDescending(c => c.Line.LineValidFrom)
            .ThenBy(c => c.Price)
            .FirstOrDefault();
        if (best is not null)
        {
            return new ProposedPrice(best.Price, currency, best.Line.DiscountPct, 2, best.Line.PriceListId, best.Converted, best.Line.ListValidFrom);
        }

        var last = data.LastPrices.Where(p => p.ItemVariantId == itemVariantId)
            .Select(p => LastCandidate(p, uoms, lineUom, currency, rates)).Where(c => c is not null).Select(c => c!)
            .OrderByDescending(c => c.Last.PurchaseDate).ThenByDescending(c => c.Last.UomId == uomId).FirstOrDefault();
        return last is null ? null : new ProposedPrice(last.Price, currency, 0m, 3, null, last.Converted, last.Last.PurchaseDate);
    }

    private sealed record Chosen(PriceListLineData Line, decimal ThresholdBase, decimal Price, bool Converted);

    private sealed record ChosenLast(LastPriceData Last, decimal Price, bool Converted);

    private static Chosen? Candidate(PriceListLineData line, Dictionary<int, ItemUomData> uoms, ItemUomData lineUom, string currency, decimal baseQty,
        IReadOnlyDictionary<string, decimal> rates)
    {
        if (!uoms.TryGetValue(line.UomId, out var rowUom) || rowUom.FactorToBase <= 0)
        {
            return null;
        }

        var threshold = line.MinQty * rowUom.FactorToBase;
        if (threshold > baseQty)
        {
            return null;
        }

        var price = line.UnitPrice;
        if (line.PricesIncludeVat)
        {
            if (rowUom.VatPercent is not { } vat)
            {
                return null;
            }

            price /= 1m + (vat / 100m);
        }

        if (!Convert(price, line.UomId, line.CurrencyCode, lineUom, rowUom, currency, rates, out var converted, out var changed))
        {
            return null;
        }

        return new Chosen(line, threshold, converted, changed || line.PricesIncludeVat);
    }

    private static ChosenLast? LastCandidate(LastPriceData last, Dictionary<int, ItemUomData> uoms, ItemUomData lineUom, string currency,
        IReadOnlyDictionary<string, decimal> rates)
    {
        if (!uoms.TryGetValue(last.UomId, out var rowUom) || rowUom.FactorToBase <= 0
            || !Convert(last.LastPrice, last.UomId, last.CurrencyCode, lineUom, rowUom, currency, rates, out var converted, out var changed))
        {
            return null;
        }

        return new ChosenLast(last, converted, changed);
    }

    /// <summary>Pretul dintr-un UM si o moneda in UM-ul liniei si in moneda ceruta; fals daca lipseste rata.</summary>
    private static bool Convert(decimal price, int fromUomId, string fromCurrency, ItemUomData lineUom, ItemUomData rowUom, string currency,
        IReadOnlyDictionary<string, decimal> rates, out decimal converted, out bool changed)
    {
        converted = price;
        changed = false;
        if (fromUomId != lineUom.UomId)
        {
            converted = converted / rowUom.FactorToBase * lineUom.FactorToBase;
            changed = true;
        }

        if (!string.Equals(fromCurrency, currency, StringComparison.Ordinal))
        {
            if (!rates.TryGetValue(fromCurrency, out var from) || !rates.TryGetValue(currency, out var to) || from <= 0 || to <= 0)
            {
                return false;
            }

            converted = converted * from / to;
            changed = true;
        }

        converted = Math.Round(converted, Decimals, MidpointRounding.AwayFromZero);
        return true;
    }
}

/// <summary>Implementarea ISupplierPriceProvider: datele vin dintr-o singura cursa spre baza, ratele din Nucleu, alegerea e logica pura.</summary>
public sealed class SupplierPriceProvider(ISupplierPriceStore store, IExchangeRateProvider exchangeRates) : ISupplierPriceProvider
{
    public async Task<IReadOnlyDictionary<int, ProposedPrice?>> ProposeAsync(int companyId, int partnerId, DateOnly date, string currencyCode,
        IReadOnlyList<(int ItemVariantId, int UomId, decimal Qty)> lines, CancellationToken ct)
    {
        var result = new Dictionary<int, ProposedPrice?>();
        if (lines.Count == 0)
        {
            return result;
        }

        var data = await store.LoadPriceDataAsync(companyId, partnerId, date, [.. lines.Select(l => l.ItemVariantId).Distinct()], ct).ConfigureAwait(false);
        var needed = data.ListLines.Select(l => l.CurrencyCode).Concat(data.LastPrices.Select(p => p.CurrencyCode)).Append(currencyCode)
            .Distinct(StringComparer.Ordinal).ToList();
        var rates = new Dictionary<string, decimal>(StringComparer.Ordinal) { ["RON"] = 1m };
        foreach (var code in needed.Where(c => c != "RON"))
        {
            try
            {
                rates[code] = (await exchangeRates.GetRateAsync(code, date, ct).ConfigureAwait(false)).PerUnit;
            }
            catch (ErpException)
            {
                // Fara curs, sursele in acea moneda sunt sarite; linia primeste urmatoarea sursa sau ramane fara pret.
            }
        }

        for (var i = 0; i < lines.Count; i++)
        {
            result[i] = SupplierPriceSelector.Select(lines[i].ItemVariantId, lines[i].UomId, lines[i].Qty, currencyCode, data, rates);
        }

        return result;
    }
}
