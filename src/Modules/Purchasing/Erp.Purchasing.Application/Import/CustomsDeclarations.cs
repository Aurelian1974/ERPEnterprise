using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Import;

// DVI-ul (02.04 A6 3.1, 3.1.1, 4.2; pasul A6.3): generat din factura de import (DVI-FF), cu liniile grupate pe codul NC8 si tara de origine, taxele propuse dupa cod,
// origine si preferinta, validarea cu contarea (taxele pe 408 = 446, TVA-ul de import platit in vama sau cu certificat de amanare) si stornarea.

public enum CustomsDeclarationStatus : byte
{
    Draft = 1,
    Validated = 3,
    Reversed = 4,
    Cancelled = 9,
}

public sealed record CustomsDeclarationHeaderDto(long Id, string? Number, int TransactionTypeId, int PartnerId, string PartnerName, string Mrn, DateOnly DeclarationDate,
    string? CustomsOfficeCode, int? BrokerPartnerId, string? DispatchCountryCode, string? OriginCountryCode, string PreferenceCode, string? ProofOfOriginType,
    string? ProofOfOriginNo, string CustomsCurrencyCode, decimal CustomsExchangeRate, string CustomsRegime, ImportVatPaymentMode VatPaymentMode, decimal CustomsValueRon,
    decimal DutyRon, decimal ExciseRon, decimal OtherTaxesRon, decimal VatBaseRon, decimal VatRon, CustomsDeclarationStatus Status, long? ReversalOfId, string? Notes,
    byte[] RowVersion);

public sealed record CustomsDeclarationLineDto(long Id, short ItemNo, string NcCode, string? OriginCountryCode, string PreferenceCode, string? ProofOfOriginType,
    string? ProofOfOriginNo, decimal NetMassKg, decimal? SupplementaryQty, decimal InvoiceValueCurrency, decimal CustomsValueRon, decimal? ProposedDutyRatePct,
    decimal? ProposedDutyRon, decimal? ProposedAdditionalRon, decimal? ProposedVatRon, decimal DutyRatePct, decimal DutyRon, decimal AdditionalDutyRatePct,
    decimal AdditionalDutyRon, decimal ExciseRon, decimal OtherTaxesRon, decimal VatBaseRon, decimal VatRatePct, decimal VatRon);

/// <summary>O sursa a liniei DVI: linia facturii de import, cu varianta ei.</summary>
public sealed record CustomsSourceDto(long LineId, long InvoiceId, long InvoiceLineId, int ItemVariantId, decimal NetAmountRon);

public sealed record CustomsDeclarationDetail(CustomsDeclarationHeaderDto Header, IReadOnlyList<CustomsDeclarationLineDto> Lines, IReadOnlyList<CustomsSourceDto> Sources);

public sealed record CustomsDeclarationRow(long Id, string? Number, string Mrn, DateOnly DeclarationDate, int PartnerId, string PartnerName, ImportVatPaymentMode VatPaymentMode,
    decimal CustomsValueRon, decimal DutyRon, decimal VatRon, CustomsDeclarationStatus Status);

/// <summary>Linia de marfa a facturii de import, cu datele ei de comert exterior (A6 4.1.1).</summary>
public sealed record CustomsInvoiceLine(long InvoiceLineId, int ItemVariantId, string? CnCode, string? OriginCountryCode, decimal NetAmount, decimal NetAmountRon,
    decimal QtyBase, decimal? NetMassKg, decimal? SupplementaryQty, decimal VatPercent);

public sealed record CustomsInvoiceData(long InvoiceId, int PartnerId, string CurrencyCode, decimal ExchangeRate, byte Status, string VatOperationType,
    string? DispatchCountryCode, IReadOnlyList<CustomsInvoiceLine> Lines);

/// <summary>O cota TVA din nomenclatorul Nucleului, in vigoare la data DVI-ului: S (cotele taxabile) sau E (scutit).</summary>
public sealed record CustomsVatRate(string Code, decimal Percent, string Category);

public sealed record CustomsLineInput(long? Id, string NcCode, string? OriginCountryCode, string? PreferenceCode, string? ProofOfOriginType, string? ProofOfOriginNo,
    decimal NetMassKg, decimal? SupplementaryQty, decimal InvoiceValueCurrency, decimal CustomsValueRon, decimal? DutyRatePct, decimal? DutyRon,
    decimal? AdditionalDutyRatePct, decimal? AdditionalDutyRon, decimal ExciseRon, decimal OtherTaxesRon, decimal VatRatePct, decimal? VatRon,
    IReadOnlyList<long> InvoiceLineIds);

public sealed record CustomsLineSave(short ItemNo, CustomsLineInput Input, decimal? ProposedDutyRatePct, decimal? ProposedDutyRon, decimal? ProposedAdditionalRon,
    decimal? ProposedVatRon, decimal DutyRatePct, decimal DutyRon, decimal AdditionalDutyRatePct, decimal AdditionalDutyRon, decimal VatBaseRon, decimal VatRon);

public sealed record CustomsSave(long? Id, int TransactionTypeId, int PartnerId, string Mrn, DateOnly DeclarationDate, string? CustomsOfficeCode, int? BrokerPartnerId,
    string? DispatchCountryCode, string? OriginCountryCode, string PreferenceCode, string? ProofOfOriginType, string? ProofOfOriginNo, string CustomsCurrencyCode,
    decimal CustomsExchangeRate, string CustomsRegime, ImportVatPaymentMode VatPaymentMode, string? Notes, IReadOnlyList<CustomsLineSave> Lines, byte[]? RowVersion);

public sealed record CustomsSaved(long Id, byte[] RowVersion, IReadOnlyList<string> Warnings);

public sealed record CustomsValidated(long Id, string Number, IReadOnlyList<string> Warnings, byte[] RowVersion);

public sealed record DutyRateDto(int Id, string CnCode, string? CountryCode, int? CountryGroupId, string PreferenceCode, byte MeasureType, decimal RatePct,
    string? ProofOfOriginType, DateOnly ValidFrom, DateOnly? ValidTo, byte Source);

public sealed record CountryGroupDto(int Id, string Code, string Name, bool IsActive, IReadOnlyList<string> Countries);

public interface ICustomsStore
{
    Task<CustomsInvoiceData?> GetInvoiceDataAsync(int companyId, long invoiceId, CancellationToken ct);

    Task<IReadOnlyList<DutyRate>> GetDutyRatesAsync(IReadOnlyCollection<string> cnCodes, CancellationToken ct);

    Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, CustomsSave save, int userId, CancellationToken ct);

    Task<CustomsDeclarationDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<CustomsDeclarationRow>> ListAsync(int companyId, DateOnly? from, DateOnly? to, CustomsDeclarationStatus? status, CancellationToken ct);

    /// <summary>O pagină a registrului de pe ecran (usp_CustomsDeclaration_Register), cu căutarea aplicată înaintea paginării.</summary>
    Task<CostSourcePage<CustomsDeclarationRow>> RegisterAsync(int companyId, CostSourceSearch search, CancellationToken ct);

    /// <summary>Cotele TVA taxabile si cea scutita, in vigoare la data declaratiei, pentru randurile din jurnalul de TVA (R211).</summary>
    Task<IReadOnlyList<CustomsVatRate>> GetVatRatesAsync(DateOnly date, CancellationToken ct);

    Task<byte[]> SetStatusAsync(long id, CustomsDeclarationStatus status, string? number, int userId, byte[] rowVersion, CancellationToken ct);

    Task<bool> IsConsumedByValidatedReceiptAsync(long id, CancellationToken ct);

    Task<int> SaveDutyRateAsync(int? id, string cnCode, string? countryCode, int? countryGroupId, string preferenceCode, byte measureType, decimal ratePct,
        string? proofOfOriginType, DateOnly validFrom, DateOnly? validTo, byte source, int userId, CancellationToken ct);

    Task<IReadOnlyList<DutyRateDto>> ListDutyRatesAsync(string? cnCode, CancellationToken ct);

    Task<int> SaveCountryGroupAsync(int? id, string code, string name, bool isActive, IReadOnlyList<string> countries, CancellationToken ct);

    Task<IReadOnlyList<CountryGroupDto>> ListCountryGroupsAsync(CancellationToken ct);
}

public static class CustomsErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "DVI-ul nu există.");

    public static ErpException Conflict(string code, string message) => new(ErpErrorKind.Conflict, code, message);
}

/// <summary>Calculul liniilor DVI la salvare (A6 4.2 pasul 3): propunerile din tabelul de taxe, baza TVA si TVA-ul; valorile din DVI raman cele finale.</summary>
public sealed class CustomsCalculator(ICustomsStore store, IPrecisionService precision, ICurrentContext context)
{
    public async Task<IReadOnlyList<CustomsLineSave>> BuildAsync(IReadOnlyList<CustomsLineInput> lines, string headerPreference, string? headerProofType,
        string? headerProofNo, DateOnly date, CancellationToken ct)
    {
        var info = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var rates = await store.GetDutyRatesAsync([.. lines.Select(l => l.NcCode).Distinct()], ct).ConfigureAwait(false);
        var result = new List<CustomsLineSave>();
        short itemNo = 0;
        foreach (var l in lines)
        {
            var preference = string.IsNullOrWhiteSpace(l.PreferenceCode) ? headerPreference : l.PreferenceCode.Trim();
            var proofType = l.ProofOfOriginType ?? headerProofType;
            var proofNo = l.ProofOfOriginNo ?? headerProofNo;
            var input = l with { PreferenceCode = preference, ProofOfOriginType = proofType, ProofOfOriginNo = proofNo };
            var proposal = ImportCostRules.Propose(rates, l.NcCode, l.OriginCountryCode, preference, !string.IsNullOrWhiteSpace(proofType) && !string.IsNullOrWhiteSpace(proofNo),
                date);
            decimal? proposedDuty = proposal.DutyRatePct is { } pr ? precision.RoundAmount(l.CustomsValueRon * pr / 100m, info) : null;
            var proposedAdditional = proposal.AdditionalRatePct > 0m ? precision.RoundAmount(l.CustomsValueRon * proposal.AdditionalRatePct / 100m, info) : (decimal?)null;
            var dutyRate = l.DutyRatePct ?? proposal.DutyRatePct ?? 0m;
            var duty = l.DutyRon ?? precision.RoundAmount(l.CustomsValueRon * dutyRate / 100m, info);
            var additionalRate = l.AdditionalDutyRatePct ?? proposal.AdditionalRatePct;
            var additional = l.AdditionalDutyRon ?? precision.RoundAmount(l.CustomsValueRon * additionalRate / 100m, info);
            var vatBase = l.CustomsValueRon + duty + additional + l.ExciseRon + l.OtherTaxesRon;
            var vat = l.VatRon ?? precision.RoundAmount(vatBase * l.VatRatePct / 100m, info);
            decimal? proposedVat = proposedDuty is { } pd
                ? precision.RoundAmount((l.CustomsValueRon + pd + (proposedAdditional ?? 0m) + l.ExciseRon + l.OtherTaxesRon) * l.VatRatePct / 100m, info)
                : null;
            result.Add(new CustomsLineSave(++itemNo, input, proposal.DutyRatePct, proposedDuty, proposedAdditional, proposedVat, dutyRate, duty, additionalRate, additional,
                vatBase, vat));
        }

        return result;
    }

    /// <summary>Avertizarile de dupa salvare: taxele, apoi TVA-ul.</summary>
    public static IReadOnlyList<string> Warnings(IReadOnlyList<CustomsLineSave> lines) =>
        [.. DutyWarnings(lines), .. CustomsRules.VatWarnings(lines.Select(l => (l.ItemNo, l.Input.NcCode, l.VatBaseRon, l.Input.VatRatePct, l.VatRon)),
            "Dacă ați schimbat cota, goliți TVA-ul liniei și se recalculează.")];

    /// <summary>Avertizarile de comparatie (4.2): taxa din DVI fata de cea propusa, peste 1 leu pe linie.</summary>
    public static IEnumerable<string> DutyWarnings(IEnumerable<CustomsLineSave> lines) =>
        lines.Where(l => l.ProposedDutyRon is { } p && Math.Abs(p + (l.ProposedAdditionalRon ?? 0m) - l.DutyRon - l.AdditionalDutyRon) > 1m)
            .Select(l => string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Linia {l.ItemNo} ({l.Input.NcCode}): taxa din DVI {l.DutyRon + l.AdditionalDutyRon:N2} diferă de cea propusă "
                + $"{l.ProposedDutyRon + (l.ProposedAdditionalRon ?? 0m):N2} (altă origine, lipsa dovezii de origine sau altă rată în TARIC)."));
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsView)]
public sealed record ListCustomsDeclarations(DateOnly? From = null, DateOnly? To = null, CustomsDeclarationStatus? Status = null) : IQuery<IReadOnlyList<CustomsDeclarationRow>>;

/// <summary>Registrul DVI de pe ecran (A6 10, a6-01): o pagină, cele mai noi întâi, cu totalul pe căutare (număr, MRN sau furnizor).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsView)]
public sealed record SearchCustomsDeclarations(string? Search = null, int Skip = 0, int Take = CostSources.DefaultTake)
    : IQuery<CostSourcePage<CustomsDeclarationRow>>, ICostSourceQuery;

internal sealed class SearchCustomsDeclarationsValidator : CostSourceValidator<SearchCustomsDeclarations>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsView)]
public sealed record GetCustomsDeclaration(long Id) : IQuery<CustomsDeclarationDetail>;

/// <summary>
/// DVI-ul din factura de import validata (DVI-FF, A6 4.2 pasul 1): liniile facturii grupate pe codul NC8 efectiv si tara de origine (datele de comert exterior ale
/// facturii), valoarea in vama la cursul vamal, masa si cantitatea suplimentara insumate, taxele propuse.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsEdit)]
[Audited("Purch.CustomsDeclaration.Generate")]
public sealed record GenerateCustomsDeclaration(long InvoiceId, string Mrn, DateOnly DeclarationDate, decimal CustomsExchangeRate, ImportVatPaymentMode VatPaymentMode,
    int? BrokerPartnerId = null, string? CustomsOfficeCode = null, string? PreferenceCode = null, string? ProofOfOriginType = null, string? ProofOfOriginNo = null)
    : ICommand<CustomsSaved>;

/// <summary>Ciorna DVI-ului cu valorile din declaratie; liniile se rescriu, sursele lor raman ale liniilor facturii date.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsEdit)]
[Audited("Purch.CustomsDeclaration.Save")]
public sealed record SaveCustomsDeclaration(long Id, string Mrn, DateOnly DeclarationDate, string? CustomsOfficeCode, int? BrokerPartnerId, string? DispatchCountryCode,
    string? OriginCountryCode, string? PreferenceCode, string? ProofOfOriginType, string? ProofOfOriginNo, decimal CustomsExchangeRate, string? CustomsRegime,
    ImportVatPaymentMode VatPaymentMode, string? Notes, IReadOnlyList<CustomsLineInput> Lines, byte[] RowVersion) : ICommand<CustomsSaved>;

/// <summary>Validarea (A6 4.2 pasii 4–6): verificarile, numarul din seria DVI, rata salvata din primul DVI cu un cod fara rata, evenimentul DVIValidat cu contarea.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsValidate)]
[Audited("Purch.CustomsDeclaration.Validate")]
public sealed record ValidateCustomsDeclaration(long Id) : ICommand<CustomsValidated>;

/// <summary>Stornarea DVI-ului (A6 4.7): refuzata cand un NIR validat i-a consumat taxele (53661); contarea cu semn opus.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsReverse)]
[Audited("Purch.CustomsDeclaration.Reverse")]
public sealed record ReverseCustomsDeclaration(long Id) : ICommand<CustomsValidated>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsView)]
public sealed record ListCustomsDutyRates(string? CnCode = null) : IQuery<IReadOnlyList<DutyRateDto>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsTariffManage)]
[Audited("Purch.CustomsDutyRate.Save")]
public sealed record SaveCustomsDutyRate(int? Id, string CnCode, string? CountryCode, int? CountryGroupId, string? PreferenceCode, byte MeasureType, decimal RatePct,
    string? ProofOfOriginType, DateOnly ValidFrom, DateOnly? ValidTo) : ICommand<int>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsView)]
public sealed record ListCustomsCountryGroups : IQuery<IReadOnlyList<CountryGroupDto>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.CustomsTariffManage)]
[Audited("Purch.CustomsCountryGroup.Save")]
public sealed record SaveCustomsCountryGroup(int? Id, string Code, string Name, bool IsActive, IReadOnlyList<string> Countries) : ICommand<int>;

internal sealed class ListCustomsDeclarationsHandler(ICustomsStore store, ICurrentContext context) : IQueryHandler<ListCustomsDeclarations, IReadOnlyList<CustomsDeclarationRow>>
{
    public Task<IReadOnlyList<CustomsDeclarationRow>> Handle(ListCustomsDeclarations request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.From, request.To, request.Status, cancellationToken);
}

internal sealed class SearchCustomsDeclarationsHandler(ICustomsStore store, ICurrentContext context)
    : IQueryHandler<SearchCustomsDeclarations, CostSourcePage<CustomsDeclarationRow>>
{
    public Task<CostSourcePage<CustomsDeclarationRow>> Handle(SearchCustomsDeclarations request, CancellationToken cancellationToken) =>
        store.RegisterAsync(context.CompanyId, CostSources.Of(request), cancellationToken);
}

internal sealed class GetCustomsDeclarationHandler(ICustomsStore store, ICurrentContext context) : IQueryHandler<GetCustomsDeclaration, CustomsDeclarationDetail>
{
    public async Task<CustomsDeclarationDetail> Handle(GetCustomsDeclaration request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw CustomsErrors.NotFound();
}

internal sealed class GenerateCustomsDeclarationValidator : AbstractValidator<GenerateCustomsDeclaration>
{
    public GenerateCustomsDeclarationValidator()
    {
        RuleFor(x => x.Mrn).Must(ImportCostRules.IsMrn).WithMessage("MRN-ul are 18 litere sau cifre.").WithErrorCode(ImportErrorCodes.MrnInvalid);
        RuleFor(x => x.CustomsExchangeRate).GreaterThan(0m).WithMessage("Cursul vamal este pozitiv.");
    }
}

internal sealed class GenerateCustomsDeclarationHandler(ICustomsStore store, CustomsCalculator calculator, ITransactionTypeService transactions, ICurrentContext context,
    IPrecisionService precision, IDocumentLinkService links, IAuditScope audit) : ICommandHandler<GenerateCustomsDeclaration, CustomsSaved>
{
    public async Task<CustomsSaved> Handle(GenerateCustomsDeclaration request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var invoice = await store.GetInvoiceDataAsync(companyId, request.InvoiceId, cancellationToken).ConfigureAwait(false)
            ?? throw InvoiceErrors.NotFound();
        if (invoice.Status != (byte)SupplierInvoiceStatus.Validated || invoice.VatOperationType != IntraEuVatRules.Import)
        {
            throw CustomsErrors.Conflict("PURCH_INVALID_DATA", "DVI-ul se generează dintr-o factură de import (A-IMP) validată.");
        }

        var transaction = (await transactions.ListForUserAsync(companyId, PurchaseDocumentTypes.ImportCustomsDeclaration, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(t => t.Code == "DVI-FF") ?? throw CustomsErrors.Conflict("PURCH_INVALID_DATA", "Tranzacția DVI-FF nu e activă în firmă.");
        var info = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var inputs = invoice.Lines
            .GroupBy(l => (Cn: l.CnCode ?? string.Empty, Origin: l.OriginCountryCode))
            .Select(g => new CustomsLineInput(null, g.Key.Cn.Length == 0 ? "00000000" : g.Key.Cn, g.Key.Origin, request.PreferenceCode, request.ProofOfOriginType,
                request.ProofOfOriginNo, g.Sum(l => l.NetMassKg ?? 0m), g.Any(l => l.SupplementaryQty is not null) ? g.Sum(l => l.SupplementaryQty ?? 0m) : null,
                g.Sum(l => l.NetAmount), precision.RoundAmount(g.Sum(l => l.NetAmount) * request.CustomsExchangeRate, info), null, null, null, null, 0m, 0m,
                g.Max(l => l.VatPercent), null, [.. g.Select(l => l.InvoiceLineId)]))
            .ToList();
        var preference = string.IsNullOrWhiteSpace(request.PreferenceCode) ? "100" : request.PreferenceCode.Trim();
        var lines = await calculator.BuildAsync(inputs, preference, request.ProofOfOriginType, request.ProofOfOriginNo, request.DeclarationDate, cancellationToken)
            .ConfigureAwait(false);
        var origins = inputs.Select(i => i.OriginCountryCode).Distinct().ToList();
        var save = new CustomsSave(null, transaction.Id, invoice.PartnerId, request.Mrn.Trim().ToUpperInvariant(), request.DeclarationDate, request.CustomsOfficeCode,
            request.BrokerPartnerId, invoice.DispatchCountryCode, origins.Count == 1 ? origins[0] : null, preference, request.ProofOfOriginType, request.ProofOfOriginNo,
            invoice.CurrencyCode, request.CustomsExchangeRate, "4000", request.VatPaymentMode, null, lines, null);
        var (id, rowVersion) = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        await CustomsLinks.SyncAsync(store, links, companyId, id, transaction.Id, LinkState.Draft, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.CustomsDeclaration", id, new { request.InvoiceId, save.Mrn, Lines = lines.Count });
        return new CustomsSaved(id, rowVersion, CustomsCalculator.Warnings(lines));
    }
}

internal sealed class SaveCustomsDeclarationValidator : AbstractValidator<SaveCustomsDeclaration>
{
    public SaveCustomsDeclarationValidator()
    {
        RuleFor(x => x.Mrn).Must(ImportCostRules.IsMrn).WithMessage("MRN-ul are 18 litere sau cifre.").WithErrorCode(ImportErrorCodes.MrnInvalid);
        RuleFor(x => x.CustomsExchangeRate).GreaterThan(0m).WithMessage("Cursul vamal este pozitiv.");
        RuleFor(x => x.Lines).NotEmpty().WithMessage("DVI-ul are cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.NcCode).Matches("^([0-9]{8}|[0-9]{10})$").WithMessage("Codul din DVI are 8 sau 10 cifre.");
            line.RuleFor(l => l.CustomsValueRon).GreaterThanOrEqualTo(0m);
            line.RuleFor(l => l.VatRatePct).InclusiveBetween(0m, 100m);
        });
    }
}

internal sealed class SaveCustomsDeclarationHandler(ICustomsStore store, CustomsCalculator calculator, ICurrentContext context, IDocumentLinkService links,
    IAuditScope audit)
    : ICommandHandler<SaveCustomsDeclaration, CustomsSaved>
{
    public async Task<CustomsSaved> Handle(SaveCustomsDeclaration request, CancellationToken cancellationToken)
    {
        var existing = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw CustomsErrors.NotFound();
        if (existing.Header.Status != CustomsDeclarationStatus.Draft)
        {
            throw CustomsErrors.Conflict("PURCH_INVALID_DATA", "DVI-ul se modifică doar în ciornă.");
        }

        var preference = string.IsNullOrWhiteSpace(request.PreferenceCode) ? "100" : request.PreferenceCode.Trim();
        var lines = await calculator.BuildAsync([.. request.Lines.Select(l => l with { NcCode = l.NcCode.Replace(" ", string.Empty, StringComparison.Ordinal) })],
            preference, request.ProofOfOriginType, request.ProofOfOriginNo, request.DeclarationDate, cancellationToken).ConfigureAwait(false);
        var h = existing.Header;
        var save = new CustomsSave(h.Id, h.TransactionTypeId, h.PartnerId, request.Mrn.Trim().ToUpperInvariant(), request.DeclarationDate, request.CustomsOfficeCode,
            request.BrokerPartnerId, request.DispatchCountryCode?.Trim().ToUpperInvariant(), request.OriginCountryCode?.Trim().ToUpperInvariant(), preference,
            request.ProofOfOriginType, request.ProofOfOriginNo, h.CustomsCurrencyCode, request.CustomsExchangeRate, request.CustomsRegime ?? h.CustomsRegime,
            request.VatPaymentMode, request.Notes, lines, request.RowVersion);
        var (id, rowVersion) = await store.SaveAsync(context.CompanyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        await CustomsLinks.SyncAsync(store, links, context.CompanyId, id, h.TransactionTypeId, LinkState.Draft, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.CustomsDeclaration", id, new { save.Mrn, Lines = lines.Count, Duty = lines.Sum(l => l.DutyRon), Vat = lines.Sum(l => l.VatRon) });
        return new CustomsSaved(id, rowVersion, CustomsCalculator.Warnings(lines));
    }
}

internal sealed class ValidateCustomsDeclarationHandler(ICustomsStore store, ITradeNomenclatureQuery nomenclature, INumberSeriesService numbers, IPeriodLock periods,
    IOutbox outbox, ICurrentContext context, IDocumentLinkService links, IPurchaseExceptionWriter exceptions, IAuditScope audit)
    : ICommandHandler<ValidateCustomsDeclaration, CustomsValidated>
{
    public async Task<CustomsValidated> Handle(ValidateCustomsDeclaration request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var dvi = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw CustomsErrors.NotFound();
        var h = dvi.Header;
        if (h.Status != CustomsDeclarationStatus.Draft)
        {
            throw CustomsErrors.Conflict("PURCH_INVALID_DATA", "DVI-ul nu e în ciornă.");
        }

        if (!ImportCostRules.IsMrn(h.Mrn))
        {
            throw new ErpException(ErpErrorKind.Validation, ImportErrorCodes.MrnInvalid, "MRN-ul are 18 litere sau cifre.");
        }

        if (await periods.IsClosedAsync(companyId, h.DeclarationDate, cancellationToken).ConfigureAwait(false))
        {
            throw CustomsErrors.Conflict("CORE_PERIOD_CLOSED", "Luna DVI-ului este închisă.");
        }

        if (h.DispatchCountryCode is null || dvi.Lines.Any(l => l.OriginCountryCode is null))
        {
            throw new ErpException(ErpErrorKind.Validation, ImportErrorCodes.CountryMissing, "DVI-ul cere țara de expediere și țara de origine pe fiecare linie.");
        }

        var warnings = new List<string>();
        var effective = await nomenclature.GetEffectiveCnCodesAsync([.. dvi.Sources.Select(s => s.ItemVariantId).Distinct()], cancellationToken).ConfigureAwait(false);
        foreach (var line in dvi.Lines)
        {
            if (!await nomenclature.IsValidCnCodeAsync(line.NcCode[..8], h.DeclarationDate, cancellationToken).ConfigureAwait(false))
            {
                throw new ErpException(ErpErrorKind.Conflict, ImportErrorCodes.CustomsCnInvalid,
                    $"Linia {line.ItemNo}: primele 8 cifre ale codului {line.NcCode} nu sunt un cod NC8 valabil la {h.DeclarationDate:dd.MM.yyyy}.");
            }

            if (line.PreferenceCode != "100" && (string.IsNullOrWhiteSpace(line.ProofOfOriginType) || string.IsNullOrWhiteSpace(line.ProofOfOriginNo)))
            {
                throw new ErpException(ErpErrorKind.Validation, ImportErrorCodes.ProofOfOriginMissing,
                    $"Linia {line.ItemNo} are preferință tarifară ({line.PreferenceCode}) fără tipul și numărul dovezii de origine.");
            }

            foreach (var source in dvi.Sources.Where(s => s.LineId == line.Id))
            {
                var cn = effective.TryGetValue(source.ItemVariantId, out var e) ? e.CnCode : null;
                if (string.IsNullOrEmpty(cn))
                {
                    throw new ErpException(ErpErrorKind.Validation, ImportErrorCodes.ItemCnMissing, $"Un articol de pe linia {line.ItemNo} nu are cod NC8.");
                }

                if (!string.Equals(cn, line.NcCode[..8], StringComparison.Ordinal))
                {
                    warnings.Add($"Linia {line.ItemNo}: codul din DVI ({line.NcCode}) diferă de codul articolului ({cn}); articolul se poate actualiza cu codul vămii.");
                }
            }
        }

        // Valoarea in vama fata de factura × cursul vamal (4.2 pasul 3): peste 5% blocheaza (53662), intre 1% si 5% avertizeaza.
        var invoiceValue = dvi.Lines.Sum(l => l.InvoiceValueCurrency) * h.CustomsExchangeRate;
        var customsValue = dvi.Lines.Sum(l => l.CustomsValueRon);
        var gap = invoiceValue == 0m ? 0m : Math.Abs(customsValue - invoiceValue) / invoiceValue * 100m;
        if (gap > 5m)
        {
            throw CustomsErrors.Conflict(ImportErrorCodes.CustomsValueMismatch,
                string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Valoarea în vamă ({customsValue:N2}) diferă de factură × cursul vamal ({invoiceValue:N2}) cu {gap:N2}%, peste 5%."));
        }

        if (gap > 1m)
        {
            warnings.Add(string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Valoarea în vamă diferă de factură × cursul vamal cu {gap:N2}%."));
        }

        var dutyDifferent = dvi.Lines.Where(l => l.ProposedDutyRon is { } p && Math.Abs(p + (l.ProposedAdditionalRon ?? 0m) - l.DutyRon - l.AdditionalDutyRon) > 1m).ToList();
        warnings.AddRange(dutyDifferent.Select(l => $"Linia {l.ItemNo}: taxa din DVI diferă de cea propusă."));
        warnings.AddRange(CustomsRules.VatWarnings(dvi.Lines.Select(l => (l.ItemNo, l.NcCode, l.VatBaseRon, l.VatRatePct, l.VatRon)),
            "Dacă nu e TVA-ul stabilit de vamă, stornați declarația și înregistrați-o din nou."));

        // TVA-ul de import intra in jurnalul de TVA pe cota lui (R211), deci cota scrisa pe linie trebuie sa fie una in vigoare la data declaratiei.
        var vatRates = await store.GetVatRatesAsync(h.DeclarationDate, cancellationToken).ConfigureAwait(false);
        if (dvi.Lines.FirstOrDefault(l => CustomsRules.VatRate(l, vatRates) is null) is { } invalid)
        {
            throw new ErpException(ErpErrorKind.Validation, ImportErrorCodes.CustomsVatRateInvalid, string.Create(CultureInfo.GetCultureInfo("ro-RO"),
                $"Linia {invalid.ItemNo}: {invalid.VatRatePct:0.##}% nu e o cotă de TVA în vigoare la {h.DeclarationDate:dd.MM.yyyy}, iar linia are TVA {invalid.VatRon:N2} lei. "
                + $"Corectați cota și goliți TVA-ul liniei, ca să fie recalculat, sau, la importul scutit, treceți TVA-ul pe 0."));
        }

        // Rata codului fara rata se salveaza din primul DVI (3.1.1 „Datele initiale”): erga omnes, sau pe tara de origine daca linia are preferinta.
        foreach (var line in dvi.Lines.Where(l => l.ProposedDutyRatePct is null))
        {
            await store.SaveDutyRateAsync(null, line.NcCode, line.PreferenceCode == "100" ? null : line.OriginCountryCode, null, line.PreferenceCode, 1, line.DutyRatePct,
                line.PreferenceCode == "100" ? null : line.ProofOfOriginType, new DateOnly(h.DeclarationDate.Year, 1, 1), null, 3, context.UserId, cancellationToken)
                .ConfigureAwait(false);
        }

        var number = (await numbers.NextAsync(companyId, PurchaseDocumentTypes.ImportCustomsDeclaration, h.DeclarationDate, cancellationToken).ConfigureAwait(false))
            .Formatted;
        var rowVersion = await store.SetStatusAsync(h.Id, CustomsDeclarationStatus.Validated, number, context.UserId, h.RowVersion, cancellationToken).ConfigureAwait(false);
        // Setul complet scris activ: acopera si ciornele salvate inainte de legaturile din Nucleu.
        await CustomsLinks.SyncAsync(store, links, companyId, h.Id, h.TransactionTypeId, LinkState.Active, cancellationToken, dvi).ConfigureAwait(false);
        // Taxa din DVI diferită de propunere (A7 3.5): o acceptă cine validează; valoarea e diferența în lei (taxa vamală plus cea suplimentară).
        foreach (var l in dutyDifferent)
        {
            var proposed = (l.ProposedDutyRon ?? 0m) + (l.ProposedAdditionalRon ?? 0m);
            var actual = l.DutyRon + l.AdditionalDutyRon;
            await exceptions.WriteAsync(new PurchaseExceptionDto(companyId, PurchaseExceptionCodes.CustomsDutyDifferent, PurchaseDocumentTypes.ImportCustomsDeclaration, h.Id,
                l.Id, h.PartnerId, actual - proposed, System.Text.Json.JsonSerializer.Serialize(new { l.ItemNo, l.NcCode, l.ProposedDutyRatePct, l.DutyRatePct, Proposed = proposed,
                    Actual = actual }), context.UserId, context.UserId, $"Taxa din DVI {h.Mrn}, linia {l.ItemNo}, diferă de propunere"), cancellationToken).ConfigureAwait(false);
        }

        await outbox.EnqueueAsync(new DVIValidat(h.Id, number, h.Mrn, h.DeclarationDate, h.VatPaymentMode, [.. dvi.Lines.Select(l => new CustomsEventLine(l.NcCode,
            l.OriginCountryCode, l.CustomsValueRon, l.DutyRon, l.AdditionalDutyRon, l.ExciseRon, l.VatBaseRon, l.VatRon))])
        {
            Accounting = CustomsRules.Accounting(dvi, number, 1m, vatRates), CompanyId = companyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.CustomsDeclaration", h.Id, new { number, h.Mrn, Duty = dvi.Lines.Sum(l => l.DutyRon), Vat = dvi.Lines.Sum(l => l.VatRon) });
        return new CustomsValidated(h.Id, number, warnings, rowVersion);
    }
}

internal sealed class ReverseCustomsDeclarationHandler(ICustomsStore store, IPeriodLock periods, IOutbox outbox, ICurrentContext context, IDocumentLinkService links,
    IAuditScope audit)
    : ICommandHandler<ReverseCustomsDeclaration, CustomsValidated>
{
    public async Task<CustomsValidated> Handle(ReverseCustomsDeclaration request, CancellationToken cancellationToken)
    {
        var dvi = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw CustomsErrors.NotFound();
        var h = dvi.Header;
        if (h.Status != CustomsDeclarationStatus.Validated)
        {
            throw CustomsErrors.Conflict("PURCH_INVALID_DATA", "Doar un DVI validat se stornează.");
        }

        if (await store.IsConsumedByValidatedReceiptAsync(h.Id, cancellationToken).ConfigureAwait(false))
        {
            throw CustomsErrors.Conflict(ImportErrorCodes.CustomsReversalHasReceipt,
                "Taxele DVI-ului sunt în costul unui NIR validat; rectificarea trece printr-un CA de corecție, nu prin stornare.");
        }

        if (await periods.IsClosedAsync(context.CompanyId, h.DeclarationDate, cancellationToken).ConfigureAwait(false))
        {
            throw CustomsErrors.Conflict("CORE_PERIOD_CLOSED", "Luna DVI-ului este închisă.");
        }

        var vatRates = await store.GetVatRatesAsync(h.DeclarationDate, cancellationToken).ConfigureAwait(false);
        var rowVersion = await store.SetStatusAsync(h.Id, CustomsDeclarationStatus.Reversed, null, context.UserId, h.RowVersion, cancellationToken).ConfigureAwait(false);
        await links.DeactivateAsync(CustomsLinks.Dest(h.Id), cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new DVIStornat(h.Id, h.Number!, h.Mrn)
        {
            Accounting = CustomsRules.Accounting(dvi, h.Number!, -1m, vatRates) with { IsReversal = true, ReversedDocumentId = h.Id },
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.CustomsDeclaration", h.Id, new { Reversed = true });
        return new CustomsValidated(h.Id, h.Number!, [], rowVersion);
    }
}

/// <summary>
/// Legaturile DVI-ului in Nucleu (A6 3.4, tranzactia DVI-FF, grupul CUSTOMS): fiecare linie de factura declarata e consumata integral de linia DVI-ului
/// care o cuprinde; drumul documentului arata factura → DVI, iar a doua declarare a aceleiasi linii e refuzata si de disponibilul Nucleului.
/// </summary>
public static class CustomsLinks
{
    public const string ConsumptionGroup = "CUSTOMS";

    public static DocumentRef Dest(long id) => new(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.ImportCustomsDeclaration, id);

    public static async Task SyncAsync(ICustomsStore store, IDocumentLinkService links, int companyId, long id, int transactionTypeId, LinkState state,
        CancellationToken ct, CustomsDeclarationDetail? detail = null)
    {
        detail ??= await store.GetAsync(companyId, id, ct).ConfigureAwait(false) ?? throw CustomsErrors.NotFound();
        var keys = detail.Sources
            .Select(s => (s.LineId, Key: new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierInvoice, s.InvoiceId, s.InvoiceLineId, ConsumptionGroup)))
            .ToList();
        if (keys.Count == 0)
        {
            await links.DeactivateAsync(Dest(id), ct).ConfigureAwait(false);
            return;
        }

        var totals = (await links.GetAvailableAsync([.. keys.Select(k => k.Key)], ct).ConfigureAwait(false)).ToDictionary(a => a.Line, a => a.Total);
        var requests = keys.Select(k => new LinkRequest(k.Key, k.LineId, totals.TryGetValue(k.Key, out var q) ? q : null, null, null)).ToList();
        await links.ConsumeAsync(companyId, Dest(id), transactionTypeId, requests, state, ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Contarea DVI-ului (A6 4.2 pasii 4–5): taxele „408 = 446” (CustomsDuty), TVA-ul „4426 = 446” (CustomsVat) sau „4426 = 4427” (CustomsVatDeferred), cu randurile lui
/// din jurnalul de TVA (C4 3.2, R211).
/// </summary>
public static class CustomsRules
{
    /// <summary>Tipurile de operatiune ale TVA-ului de import (C4 3.2): certificatul de amanare, scutirea si TVA-ul platit in vama, pe cote (A-IMP-S21).</summary>
    public const string DeferredVatType = "A-IMP-AM";
    public const string ExemptVatType = "A-IMP-E";
    public const string PaidVatTypePrefix = "A-IMP-S";

    /// <summary>Cota din nomenclator a liniei: linia fara TVA e scutita; null cand TVA-ul ei e pe o cota care nu e in vigoare la data declaratiei.</summary>
    public static CustomsVatRate? VatRate(CustomsDeclarationLineDto line, IReadOnlyList<CustomsVatRate> rates) =>
        line.VatRon == 0m ? rates.FirstOrDefault(r => r.Category == "E") ?? new CustomsVatRate("E0", 0m, "E")
            : rates.FirstOrDefault(r => r.Category == "S" && r.Percent == line.VatRatePct);

    public static SupplierInvoiceVatLine VatLine(CustomsDeclarationLineDto line, ImportVatPaymentMode mode, CustomsVatRate rate, decimal sign)
    {
        var type = line.VatRon == 0m ? ExemptVatType
            : mode == ImportVatPaymentMode.DeferralCertificate ? DeferredVatType
            : PaidVatTypePrefix + rate.Percent.ToString("0", CultureInfo.InvariantCulture);
        return new SupplierInvoiceVatLine(type, rate.Code, rate.Percent, line.VatBaseRon * sign, line.VatRon * sign, line.VatRon * sign);
    }

    /// <summary>
    /// Avertizarile de TVA (A6 4.2 pasul 3): TVA-ul liniei difera cu peste 1 leu de cota ei aplicata la baza, de obicei fiindca s-a corectat numai cota. Linia fara
    /// TVA e scutita si nu se compara. <paramref name="advice"/>: ce se mai poate face, altceva pe ciorna decat pe declaratia validata.
    /// </summary>
    public static IEnumerable<string> VatWarnings(IEnumerable<(short ItemNo, string NcCode, decimal VatBaseRon, decimal VatRatePct, decimal VatRon)> lines, string advice) =>
        lines.Where(l => l.VatRon != 0m && Math.Abs(l.VatRon - l.VatBaseRon * l.VatRatePct / 100m) > 1m)
            .Select(l => string.Create(CultureInfo.GetCultureInfo("ro-RO"), $"Linia {l.ItemNo} ({l.NcCode}): TVA-ul din DVI {l.VatRon:N2} nu este {l.VatRatePct:0.##}% din baza TVA "
                + $"{l.VatBaseRon:N2}. {advice}"));

    /// <summary>
    /// Blocul de contare al DVI-ului. Randurile de TVA lipsesc numai la stornarea unui DVI validat inainte de verificarea cotei (R211), cu o cota care nu exista:
    /// nota lui se storneaza oricum din nota originala.
    /// </summary>
    public static AccountingPayload Accounting(CustomsDeclarationDetail dvi, string number, decimal sign, IReadOnlyList<CustomsVatRate> rates)
    {
        var h = dvi.Header;
        var components = new List<AccountingComponent>();
        foreach (var l in dvi.Lines)
        {
            var taxes = l.DutyRon + l.AdditionalDutyRon + l.ExciseRon + l.OtherTaxesRon;
            var reference = l.Id.ToString(CultureInfo.InvariantCulture);
            if (taxes != 0m)
            {
                components.Add(new AccountingComponent("CustomsDuty", taxes * sign, taxes * sign) { PartnerId = h.PartnerId, SourceLineRef = reference });
            }

            if (l.VatRon != 0m)
            {
                var name = h.VatPaymentMode == ImportVatPaymentMode.DeferralCertificate ? "CustomsVatDeferred" : "CustomsVat";
                components.Add(new AccountingComponent(name, l.VatRon * sign, l.VatRon * sign)
                {
                    PartnerId = h.PartnerId, SourceLineRef = reference, OperationTypeCode = IntraEuVatRules.Import, VatCategory = "S",
                });
            }
        }

        var vatLines = dvi.Lines.Select(l => VatRate(l, rates) is { } rate ? VatLine(l, h.VatPaymentMode, rate, sign) : null).ToList();
        return new AccountingPayload(PurchaseDocumentTypes.ImportCustomsDeclaration, number, h.DeclarationDate, h.DeclarationDate, "RON", 1m, [], components)
        {
            SourceModule = "Purchasing", DocumentId = h.Id, PartnerId = h.PartnerId, InvoiceVatLines = vatLines.Contains(null) ? null : [.. vatLines.OfType<SupplierInvoiceVatLine>()],
        };
    }
}

internal sealed class ListCustomsDutyRatesHandler(ICustomsStore store) : IQueryHandler<ListCustomsDutyRates, IReadOnlyList<DutyRateDto>>
{
    public Task<IReadOnlyList<DutyRateDto>> Handle(ListCustomsDutyRates request, CancellationToken cancellationToken) =>
        store.ListDutyRatesAsync(request.CnCode, cancellationToken);
}

internal sealed class SaveCustomsDutyRateValidator : AbstractValidator<SaveCustomsDutyRate>
{
    public SaveCustomsDutyRateValidator()
    {
        RuleFor(x => x.CnCode).Matches("^([0-9]{8}|[0-9]{10})$").WithMessage("Codul are 8 sau 10 cifre.");
        RuleFor(x => x).Must(x => x.CountryCode is null || x.CountryGroupId is null).WithMessage("Rata e pe o țară sau pe un grup, nu pe amândouă.")
            .OverridePropertyName("CountryCode");
        RuleFor(x => x.MeasureType).InclusiveBetween((byte)1, (byte)3);
        RuleFor(x => x.RatePct).InclusiveBetween(0m, 1000m);
        RuleFor(x => x.ValidTo).Must((x, to) => to is null || to >= x.ValidFrom).WithMessage("„Valabil până la” e după „Valabil de la”.");
    }
}

internal sealed class SaveCustomsDutyRateHandler(ICustomsStore store, ICurrentContext context) : ICommandHandler<SaveCustomsDutyRate, int>
{
    public Task<int> Handle(SaveCustomsDutyRate request, CancellationToken cancellationToken) =>
        store.SaveDutyRateAsync(request.Id, request.CnCode, request.CountryCode?.Trim().ToUpperInvariant(), request.CountryGroupId,
            string.IsNullOrWhiteSpace(request.PreferenceCode) ? "100" : request.PreferenceCode.Trim(), request.MeasureType, request.RatePct, request.ProofOfOriginType,
            request.ValidFrom, request.ValidTo, 1, context.UserId, cancellationToken);
}

internal sealed class ListCustomsCountryGroupsHandler(ICustomsStore store) : IQueryHandler<ListCustomsCountryGroups, IReadOnlyList<CountryGroupDto>>
{
    public Task<IReadOnlyList<CountryGroupDto>> Handle(ListCustomsCountryGroups request, CancellationToken cancellationToken) => store.ListCountryGroupsAsync(cancellationToken);
}

internal sealed class SaveCustomsCountryGroupHandler(ICustomsStore store) : ICommandHandler<SaveCustomsCountryGroup, int>
{
    public Task<int> Handle(SaveCustomsCountryGroup request, CancellationToken cancellationToken) =>
        store.SaveCountryGroupAsync(request.Id, request.Code.Trim(), request.Name.Trim(), request.IsActive,
            [.. request.Countries.Select(c => c.Trim().ToUpperInvariant()).Distinct()], cancellationToken);
}
