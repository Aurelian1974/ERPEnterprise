using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Domain;
using MediatR;

namespace Erp.FixedAssets.Application.Reports;

// Rapoartele partii M5 (02.15 M5 10, macheta m5-05; pasul M5.7): registrul iesirilor, rezultatul din cedari, imputarile, materialele recuperate.
// Numai iesirile validate si nestornate. Sumele pleaca spre client ca text invariant; toate cer dreptul de valori. Exportul trece prin
// ExportFixedAssetReport.

/// <summary>
/// O linie a registrului iesirilor (pe fisa; componentele cu IsComponent): valorile BOOK la iesire, valoarea fiscala ramasa, venitul liniei (pretul
/// facturii, valoarea de aport) si rezultatul = venitul − valoarea neta.
/// </summary>
public sealed record DisposalRegisterRowDto(long DisposalId, string? Number, DateOnly DocumentDate, string TransactionCode, string DisposalKind, long AssetId,
    string InventoryNumber, string Name, string AssetGroupCode, bool IsComponent, string? PartnerName, string GrossValue, string AccumulatedDepreciation,
    string Impairment, string NetValue, string TaxNetValue, string? IncomeAmount, string Result);

/// <summary>Registrul iesirilor pe perioada, cu totalurile pe tranzactie.</summary>
public sealed record DisposalRegisterDto(DateOnly From, DateOnly To, IReadOnlyList<DisposalRegisterRowDto> Rows, IReadOnlyList<DisposalRegisterTotalDto> Totals);

public sealed record DisposalRegisterTotalDto(string TransactionCode, int Assets, string GrossValue, string NetValue, string IncomeAmount, string Result);

/// <summary>Rezultatul din cedari al anului (vanzarea si transferul in grup): venitul (7583), valoarea neta (6583) si castigul net, pe fisa.</summary>
public sealed record DisposalResultDto(int Year, IReadOnlyList<DisposalResultRowDto> Rows, string Income, string NetValue, string Result);

public sealed record DisposalResultRowDto(long DisposalId, string? Number, DateOnly DocumentDate, string TransactionCode, long AssetId, string InventoryNumber,
    string Name, string Income, string NetValue, string Result);

/// <summary>O imputare (lipsa imputata): persoana, fisa, suma fara TVA, scadenta si actul.</summary>
public sealed record DisposalChargeReportDto(long DisposalId, string? Number, DateOnly DocumentDate, long AssetId, string InventoryNumber, string Name,
    int? EmployeeId, string? PersonName, bool IsEmployee, string Amount, DateOnly? DueDate, string? DecisionRef);

/// <summary>Un material recuperat la casare: articolul, cantitatea, pretul de valorificare, valoarea si intrarea NIR-REC.</summary>
public sealed record RecoveredMaterialReportDto(long DisposalId, string? Number, DateOnly DocumentDate, string VariantCode, string VariantName, string UomCode,
    string Qty, string UnitPrice, string Amount, string? RecoveryStockNumber);

public sealed record DisposalRegisterRow(long DisposalId, string? Number, DateOnly DocumentDate, string TransactionCode, string DisposalKind, long AssetId,
    string InventoryNumber, string Name, string AssetGroupCode, bool IsComponent, string? PartnerName, decimal GrossValue, decimal AccumulatedDepreciation,
    decimal Impairment, decimal NetValue, decimal TaxNetValue, decimal? IncomeAmount);

public sealed record DisposalChargeReportRow(long DisposalId, string? Number, DateOnly DocumentDate, long AssetId, string InventoryNumber, string Name,
    int? EmployeeId, string? PersonName, bool IsEmployee, decimal Amount, DateOnly? DueDate, string? DecisionRef);

public sealed record RecoveredMaterialReportRow(long DisposalId, string? Number, DateOnly DocumentDate, string VariantCode, string VariantName, string UomCode,
    decimal Qty, decimal UnitPrice, decimal Amount, string? RecoveryStockNumber);

public interface IDisposalReportStore
{
    Task<IReadOnlyList<DisposalRegisterRow>> RegisterAsync(int companyId, DateOnly from, DateOnly to, int? transactionTypeId, int? assetGroupId,
        CancellationToken ct);

    Task<IReadOnlyList<DisposalChargeReportRow>> ChargesAsync(int companyId, DateOnly from, DateOnly to, int? employeeId, CancellationToken ct);

    Task<IReadOnlyList<RecoveredMaterialReportRow>> RecoveriesAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}

public static class DisposalReportCodes
{
    public const string Register = "disposals";
    public const string Results = "disposal-results";
    public const string Charges = "charges";
    public const string Recoveries = "recovered-materials";
}

/// <summary>Registrul iesirilor (m5-05): perioada (implicit anul curent pana azi), optional tranzactia si grupa.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetDisposalRegister(DateOnly? From = null, DateOnly? To = null, int? TransactionTypeId = null, int? AssetGroupId = null)
    : IQuery<DisposalRegisterDto>;

/// <summary>Rezultatul din cedari al anului (implicit anul curent).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetDisposalResults(int? Year = null) : IQuery<DisposalResultDto>;

/// <summary>Imputarile din perioada (implicit anul curent pana azi), optional pe un angajat.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetDisposalCharges(DateOnly? From = null, DateOnly? To = null, int? EmployeeId = null) : IQuery<IReadOnlyList<DisposalChargeReportDto>>;

/// <summary>Materialele recuperate din casarile perioadei (implicit anul curent pana azi).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetRecoveredMaterials(DateOnly? From = null, DateOnly? To = null) : IQuery<IReadOnlyList<RecoveredMaterialReportDto>>;

internal static class DisposalReportRules
{
    /// <summary>Felurile cu rezultat din cedare (7583 contra 6583): vanzarea si transferul in grup.</summary>
    public static bool IsCession(string kind) => kind is DisposalKinds.Sale or DisposalKinds.Group;

    /// <summary>Rezultatul liniei: venitul (0 fara venit) minus valoarea neta.</summary>
    public static decimal Result(DisposalRegisterRow r) => (r.IncomeAmount ?? 0m) - r.NetValue;

    public static (DateOnly From, DateOnly To) YearToDate(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var period = (From: from ?? new DateOnly(today.Year, 1, 1), To: to ?? today);
        ReportChecks.Require(period.From <= period.To, "to", "Sfârșitul perioadei este înaintea începutului.");
        ReportChecks.Require(period.To.DayNumber - period.From.DayNumber <= 3660, "to", "Perioada are cel mult 10 ani.");
        return period;
    }

    public static string Money(decimal value) => RegisterMoney.Text(value, true)!;
}

internal sealed class DisposalReportHandlers(IDisposalReportStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetDisposalRegister, DisposalRegisterDto>, IQueryHandler<GetDisposalResults, DisposalResultDto>,
    IQueryHandler<GetDisposalCharges, IReadOnlyList<DisposalChargeReportDto>>, IQueryHandler<GetRecoveredMaterials, IReadOnlyList<RecoveredMaterialReportDto>>
{
    public async Task<DisposalRegisterDto> Handle(GetDisposalRegister request, CancellationToken cancellationToken)
    {
        var (from, to) = DisposalReportRules.YearToDate(request.From, request.To, BusinessDay.Today(time));
        var rows = await store.RegisterAsync(context.CompanyId, from, to, request.TransactionTypeId, request.AssetGroupId, cancellationToken).ConfigureAwait(false);
        var money = DisposalReportRules.Money;
        return new DisposalRegisterDto(from, to,
            [.. rows.Select(r => new DisposalRegisterRowDto(r.DisposalId, r.Number, r.DocumentDate, r.TransactionCode, r.DisposalKind, r.AssetId, r.InventoryNumber,
                r.Name, r.AssetGroupCode, r.IsComponent, r.PartnerName, money(r.GrossValue), money(r.AccumulatedDepreciation), money(r.Impairment),
                money(r.NetValue), money(r.TaxNetValue), RegisterMoney.Text(r.IncomeAmount, true), money(DisposalReportRules.Result(r))))],
            [.. rows.GroupBy(r => r.TransactionCode, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new DisposalRegisterTotalDto(g.Key, g.Count(r => !r.IsComponent), money(g.Sum(r => r.GrossValue)), money(g.Sum(r => r.NetValue)),
                    money(g.Sum(r => r.IncomeAmount ?? 0m)), money(g.Sum(DisposalReportRules.Result))))]);
    }

    public async Task<DisposalResultDto> Handle(GetDisposalResults request, CancellationToken cancellationToken)
    {
        var year = request.Year ?? BusinessDay.Today(time).Year;
        ReportChecks.Require(year is >= 2000 and <= 2100, "year", "Anul este între 2000 și 2100.");
        var rows = (await store.RegisterAsync(context.CompanyId, new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), null, null, cancellationToken)
            .ConfigureAwait(false)).Where(r => DisposalReportRules.IsCession(r.DisposalKind)).ToList();
        var money = DisposalReportRules.Money;
        return new DisposalResultDto(year,
            [.. rows.Select(r => new DisposalResultRowDto(r.DisposalId, r.Number, r.DocumentDate, r.TransactionCode, r.AssetId, r.InventoryNumber, r.Name,
                money(r.IncomeAmount ?? 0m), money(r.NetValue), money(DisposalReportRules.Result(r))))],
            money(rows.Sum(r => r.IncomeAmount ?? 0m)), money(rows.Sum(r => r.NetValue)), money(rows.Sum(DisposalReportRules.Result)));
    }

    public async Task<IReadOnlyList<DisposalChargeReportDto>> Handle(GetDisposalCharges request, CancellationToken cancellationToken)
    {
        var (from, to) = DisposalReportRules.YearToDate(request.From, request.To, BusinessDay.Today(time));
        var rows = await store.ChargesAsync(context.CompanyId, from, to, request.EmployeeId, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new DisposalChargeReportDto(r.DisposalId, r.Number, r.DocumentDate, r.AssetId, r.InventoryNumber, r.Name, r.EmployeeId,
            r.PersonName, r.IsEmployee, DisposalReportRules.Money(r.Amount), r.DueDate, r.DecisionRef))];
    }

    public async Task<IReadOnlyList<RecoveredMaterialReportDto>> Handle(GetRecoveredMaterials request, CancellationToken cancellationToken)
    {
        var (from, to) = DisposalReportRules.YearToDate(request.From, request.To, BusinessDay.Today(time));
        var rows = await store.RecoveriesAsync(context.CompanyId, from, to, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new RecoveredMaterialReportDto(r.DisposalId, r.Number, r.DocumentDate, r.VariantCode, r.VariantName, r.UomCode,
            Quantity(r.Qty), Quantity(r.UnitPrice), DisposalReportRules.Money(r.Amount), r.RecoveryStockNumber))];
    }

    private static string Quantity(decimal value) => value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Tabelele de export ale rapoartelor M5 (apelate din ExportFixedAssetReport).</summary>
internal static class DisposalReportTables
{
    public static bool Handles(string code) => code is DisposalReportCodes.Register or DisposalReportCodes.Results or DisposalReportCodes.Charges
        or DisposalReportCodes.Recoveries;

    public static async Task<(ReportTable Table, string FileName)> BuildAsync(ISender sender, ExportFixedAssetReport request, CancellationToken ct)
    {
        switch (request.Code)
        {
            case DisposalReportCodes.Register:
                {
                    var report = await sender.Send(new GetDisposalRegister(request.From, request.To, request.TransactionTypeId, request.AssetGroupId), ct)
                        .ConfigureAwait(false);
                    return (new ReportTable("Registrul ieșirilor", "Iesiri", [
                            new("document", "Documentul"), new("date", "Data"), new("number", "Nr. inventar"), new("name", "Denumire"), new("group", "Grupa"),
                            new("partner", "Partenerul"), new("gross", "Valoare de intrare", true), new("depreciation", "Amortizare", true),
                            new("impairment", "Depreciere", true), new("net", "Valoare netă", true), new("tax", "Valoare fiscală rămasă", true),
                            new("income", "Venit", true), new("result", "Rezultat", true),
                        ],
                        [.. report.Rows.Select(r => (IReadOnlyList<string?>)[$"{r.TransactionCode} {r.Number}", ReportText.Day(r.DocumentDate),
                            r.IsComponent ? $"  {r.InventoryNumber}" : r.InventoryNumber, r.Name, r.AssetGroupCode, r.PartnerName, ReportText.Money(r.GrossValue),
                            ReportText.Money(r.AccumulatedDepreciation), ReportText.Money(r.Impairment), ReportText.Money(r.NetValue), ReportText.Money(r.TaxNetValue),
                            ReportText.Money(r.IncomeAmount), ReportText.Money(r.Result)])],
                        [$"Ieșirile validate între {ReportText.Day(report.From)} și {ReportText.Day(report.To)}",
                            .. report.Totals.Select(x => $"{x.TransactionCode}: {x.Assets} fișe, valoare netă {ReportText.Money(x.NetValue)}, rezultat {ReportText.Money(x.Result)}")]),
                        $"registru-iesiri-{report.From:yyyyMMdd}-{report.To:yyyyMMdd}");
                }

            case DisposalReportCodes.Results:
                {
                    var report = await sender.Send(new GetDisposalResults(request.Year), ct).ConfigureAwait(false);
                    return (new ReportTable("Rezultatul din cedări", "Cedari", [
                            new("document", "Documentul"), new("date", "Data"), new("number", "Nr. inventar"), new("name", "Denumire"),
                            new("income", "Venit (7583)", true), new("net", "Valoare netă (6583)", true), new("result", "Câștig net", true),
                        ],
                        [.. report.Rows.Select(r => (IReadOnlyList<string?>)[$"{r.TransactionCode} {r.Number}", ReportText.Day(r.DocumentDate), r.InventoryNumber,
                            r.Name, ReportText.Money(r.Income), ReportText.Money(r.NetValue), ReportText.Money(r.Result)])],
                        [$"Anul {report.Year}: venituri {ReportText.Money(report.Income)}, valoare netă {ReportText.Money(report.NetValue)}, câștig net {ReportText.Money(report.Result)}"]),
                        $"rezultat-cedari-{report.Year}");
                }

            case DisposalReportCodes.Charges:
                {
                    var rows = await sender.Send(new GetDisposalCharges(request.From, request.To, request.EmployeeId), ct).ConfigureAwait(false);
                    return (new ReportTable("Imputări", "Imputari", [
                            new("person", "Persoana"), new("kind", "Tip"), new("document", "Documentul"), new("date", "Data"), new("number", "Nr. inventar"),
                            new("name", "Denumire"), new("amount", "Suma imputată", true), new("due", "Scadența"), new("decision", "Actul"),
                        ],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.PersonName, r.IsEmployee ? "angajat" : "terț", r.Number,
                            ReportText.Day(r.DocumentDate), r.InventoryNumber, r.Name, ReportText.Money(r.Amount), r.DueDate is { } d ? ReportText.Day(d) : null,
                            r.DecisionRef])],
                        [$"Lipsurile imputate: {rows.Count}; suma fără TVA (în afara sferei TVA)"]),
                        "imputari");
                }

            default:
                {
                    var rows = await sender.Send(new GetRecoveredMaterials(request.From, request.To), ct).ConfigureAwait(false);
                    return (new ReportTable("Materiale recuperate", "Recuperari", [
                            new("document", "Casarea"), new("date", "Data"), new("code", "Codul"), new("name", "Articolul"), new("qty", "Cantitatea", true),
                            new("uom", "UM"), new("price", "Preț de valorificare", true), new("amount", "Valoarea", true), new("intake", "Intrarea"),
                        ],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Number, ReportText.Day(r.DocumentDate), r.VariantCode, r.VariantName, r.Qty,
                            r.UomCode, r.UnitPrice, ReportText.Money(r.Amount), r.RecoveryStockNumber])],
                        [$"Materialele recuperate din casări: {rows.Count}"]),
                        "materiale-recuperate");
                }
        }
    }
}
