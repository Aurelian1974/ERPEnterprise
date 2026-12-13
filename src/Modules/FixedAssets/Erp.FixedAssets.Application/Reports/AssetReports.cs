using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using MediatR;

namespace Erp.FixedAssets.Application.Reports;

// Rapoartele partii M2 (02.15 M2 10; pasul M2.7f): fisele fara PIF, garantiile care expira si intrarile in perioada. „Imobilizari de preluat” si
// „Investitii in curs” sunt ecranele m2-03 si m2-05. Exportul (Excel, CSV, PDF) il face motorul comun al Nucleului (IReportExporter).

/// <summary>O fisa in curs de punere in functiune (starea 1), cu vechimea de la intrare. BookGross lipseste fara dreptul de valori.</summary>
public sealed record AssetWithoutCommissioningDto(long Id, string InventoryNumber, string Name, string AssetGroupCode, DateOnly IntakeDate, int AgeDays,
    long? IntakeId, string? IntakeNumber, string? TransactionCode, string? LocationName, string? ResponsibleName, string? BookGross);

/// <summary>O fisa activa cu garantia furnizorului care expira in fereastra ceruta.</summary>
public sealed record ExpiringWarrantyDto(long Id, string InventoryNumber, string Name, string AssetGroupCode, string? SerialNumber, DateOnly WarrantyUntil,
    int DaysLeft, string? SupplierName, string? LocationName, string? ResponsibleName);

/// <summary>Intrarile unei perioade pe mod de obtinere si grupa: fisele (nete de stornari) si valoarea pe regimul contabil, ca text invariant.</summary>
public sealed record AssetIntakeSummaryRowDto(string AcquisitionModeCode, string AcquisitionModeName, string AssetGroupCode, string AssetGroupName, int Assets,
    string Value);

public sealed record AssetIntakeSummaryDto(DateOnly From, DateOnly To, IReadOnlyList<AssetIntakeSummaryRowDto> Rows, int Assets, string Value);

public sealed record AssetWithoutCommissioningRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, DateOnly IntakeDate, int AgeDays,
    long? IntakeId, string? IntakeNumber, string? TransactionCode, string? LocationName, string? ResponsibleName, decimal? BookGross);

public sealed record AssetIntakeSummaryRow(string AcquisitionModeCode, string AcquisitionModeName, string AssetGroupCode, string AssetGroupName, int Assets,
    decimal Value);

/// <summary>Portul rapoartelor (fa.usp_AssetReport_WithoutCommissioning, _WarrantyExpiring, _Intakes).</summary>
public interface IAssetReportStore
{
    Task<IReadOnlyList<AssetWithoutCommissioningRow>> WithoutCommissioningAsync(int companyId, DateOnly today, int minAgeDays, CancellationToken ct);

    Task<IReadOnlyList<ExpiringWarrantyDto>> WarrantyExpiringAsync(int companyId, DateOnly today, int days, CancellationToken ct);

    Task<IReadOnlyList<AssetIntakeSummaryRow>> IntakesAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}

/// <summary>Codurile rapoartelor pentru export.</summary>
public static class AssetReportCodes
{
    public const string WithoutCommissioning = "without-commissioning";
    public const string WarrantyExpiring = "warranty-expiring";
    public const string Intakes = "intakes";
    public const string DepreciationMonth = "depreciation-month";
    public const string FullyDepreciated = "fully-depreciated";
    public const string DepreciationSheet = "depreciation-sheet";
    public const string TaxDifferences = "tax-differences";
}

/// <summary>Fisele fara PIF, cele mai vechi intai; MinAgeDays = 30 da fisele care cer atentie (M2 2 regula 4).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetsWithoutCommissioning(int MinAgeDays = 0) : IQuery<IReadOnlyList<AssetWithoutCommissioningDto>>;

/// <summary>Garantiile care expira in urmatoarele Days zile (implicit 60, M2 10).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetExpiringWarranties(int Days = 60) : IQuery<IReadOnlyList<ExpiringWarrantyDto>>;

/// <summary>Intrarile in perioada, pe mod de obtinere si grupa (implicit luna curenta). Raportul e de valori, deci cere dreptul de valori.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetAssetIntakeSummary(DateOnly? From = null, DateOnly? To = null) : IQuery<AssetIntakeSummaryDto>;

/// <summary>
/// Exportul unui raport M2 (without-commissioning, warranty-expiring, intakes) sau M3 (depreciation-month cu PeriodMonth, fully-depreciated,
/// depreciation-sheet = fisa de amortizare tiparibila a bunului AssetId, tax-differences = contabil vs fiscal pe Year); drepturile raportului se verifica la rularea lui. BookCode implicit BOOK.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record ExportFixedAssetReport(string Code, int? MinAgeDays = null, int? Days = null, DateOnly? From = null, DateOnly? To = null,
    ReportFormat Format = ReportFormat.Excel, DateOnly? PeriodMonth = null, long? AssetId = null, string? BookCode = null, int? Year = null,
    int? EmployeeId = null, int? AssetGroupId = null, int? TransactionTypeId = null, byte? Status = null, int? PartnerId = null)
    : IQuery<ExportedFile>;

/// <summary>Verificarile parametrilor (pipeline-ul valideaza doar comenzile, deci interogarile se verifica in handler).</summary>
internal static class ReportChecks
{
    public static void Require(bool condition, string field, string message)
    {
        if (!condition)
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] });
        }
    }
}

internal static class ReportText
{
    public static string Day(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>Suma in formatul romanesc al exportului (1.234,56).</summary>
    public static string Money(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero).ToString("#,##0.00", CultureInfo.GetCultureInfo("ro-RO"));

    /// <summary>Suma ca text invariant (din DTO) in formatul exportului.</summary>
    public static string? Money(string? invariant) => invariant is null ? null : Money(decimal.Parse(invariant, CultureInfo.InvariantCulture));

    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today) =>
        (from ?? new DateOnly(today.Year, today.Month, 1), to ?? today);
}

internal sealed class AssetReportHandlers(IAssetReportStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetAssetsWithoutCommissioning, IReadOnlyList<AssetWithoutCommissioningDto>>, IQueryHandler<GetExpiringWarranties, IReadOnlyList<ExpiringWarrantyDto>>,
    IQueryHandler<GetAssetIntakeSummary, AssetIntakeSummaryDto>
{
    public async Task<IReadOnlyList<AssetWithoutCommissioningDto>> Handle(GetAssetsWithoutCommissioning request, CancellationToken cancellationToken)
    {
        ReportChecks.Require(request.MinAgeDays is >= 0 and <= 3650, "minAgeDays", "Vechimea minimă este între 0 și 3650 de zile.");
        var visible = context.HasPermission(FixedAssetsPermissions.AssetViewValues);
        var rows = await store.WithoutCommissioningAsync(context.CompanyId, BusinessDay.Today(time), request.MinAgeDays, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetWithoutCommissioningDto(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.IntakeDate, r.AgeDays, r.IntakeId,
            r.IntakeNumber, r.TransactionCode, r.LocationName, r.ResponsibleName, RegisterMoney.Text(r.BookGross, visible)))];
    }

    public Task<IReadOnlyList<ExpiringWarrantyDto>> Handle(GetExpiringWarranties request, CancellationToken cancellationToken)
    {
        ReportChecks.Require(request.Days is >= 1 and <= 730, "days", "Fereastra este între 1 și 730 de zile.");
        return store.WarrantyExpiringAsync(context.CompanyId, BusinessDay.Today(time), request.Days, cancellationToken);
    }

    public async Task<AssetIntakeSummaryDto> Handle(GetAssetIntakeSummary request, CancellationToken cancellationToken)
    {
        var (from, to) = ReportText.Period(request.From, request.To, BusinessDay.Today(time));
        ReportChecks.Require(from <= to, "to", "Sfârșitul perioadei este înaintea începutului.");
        ReportChecks.Require(to.DayNumber - from.DayNumber <= 3660, "to", "Perioada are cel mult 10 ani.");
        var rows = await store.IntakesAsync(context.CompanyId, from, to, cancellationToken).ConfigureAwait(false);
        return new AssetIntakeSummaryDto(from, to,
            [.. rows.Select(r => new AssetIntakeSummaryRowDto(r.AcquisitionModeCode, r.AcquisitionModeName, r.AssetGroupCode, r.AssetGroupName, r.Assets,
                RegisterMoney.Text(r.Value, true)!))],
            rows.Sum(r => r.Assets), RegisterMoney.Text(rows.Sum(r => r.Value), true)!);
    }
}

internal sealed class ExportFixedAssetReportHandler(ISender sender, IReportExporter exporter, TimeProvider time) : IQueryHandler<ExportFixedAssetReport, ExportedFile>
{
    public async Task<ExportedFile> Handle(ExportFixedAssetReport request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        ReportTable table;
        string fileName;
        switch (request.Code)
        {
            case AssetReportCodes.WithoutCommissioning:
                {
                    var minAge = request.MinAgeDays ?? 0;
                    var rows = await sender.Send(new GetAssetsWithoutCommissioning(minAge), cancellationToken).ConfigureAwait(false);
                    var values = rows.Any(r => r.BookGross is not null);
                    List<ReportColumn> columns =
                    [
                        new("number", "Nr. inventar"), new("name", "Denumire"), new("group", "Grupa"), new("intakeDate", "Data intrării"),
                        new("age", "Vechime (zile)", true), new("intake", "Intrarea"), new("location", "Locația"), new("responsible", "Responsabil"),
                    ];
                    if (values)
                    {
                        columns.Add(new("value", "Valoare contabilă", true));
                    }

                    var lines = new List<IReadOnlyList<string?>>();
                    foreach (var r in rows)
                    {
                        var line = new List<string?>
                        {
                            r.InventoryNumber, r.Name, r.AssetGroupCode, ReportText.Day(r.IntakeDate), r.AgeDays.ToString(CultureInfo.InvariantCulture),
                            r.IntakeNumber is null ? r.TransactionCode : $"{r.TransactionCode} {r.IntakeNumber}", r.LocationName, r.ResponsibleName,
                        };
                        if (values)
                        {
                            line.Add(ReportText.Money(r.BookGross));
                        }

                        lines.Add(line);
                    }

                    table = new ReportTable("Fișe fără PIF", "Fise fara PIF", columns, lines,
                        [minAge > 0 ? $"Fișele în curs de punere în funcțiune de cel puțin {minAge} zile, la {ReportText.Day(today)}"
                            : $"Fișele în curs de punere în funcțiune, la {ReportText.Day(today)}"]);
                    fileName = $"fise-fara-pif-{today:yyyyMMdd}";
                    break;
                }

            case AssetReportCodes.WarrantyExpiring:
                {
                    var days = request.Days ?? 60;
                    var rows = await sender.Send(new GetExpiringWarranties(days), cancellationToken).ConfigureAwait(false);
                    table = new ReportTable("Garanții care expiră", "Garantii", [
                            new("number", "Nr. inventar"), new("name", "Denumire"), new("group", "Grupa"), new("serial", "Seria"), new("until", "Garanție până la"),
                            new("left", "Zile rămase", true), new("supplier", "Furnizor"), new("location", "Locația"), new("responsible", "Responsabil"),
                        ],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.InventoryNumber, r.Name, r.AssetGroupCode, r.SerialNumber, ReportText.Day(r.WarrantyUntil),
                            r.DaysLeft.ToString(CultureInfo.InvariantCulture), r.SupplierName, r.LocationName, r.ResponsibleName])],
                        [$"Garanțiile care expiră în {days} de zile de la {ReportText.Day(today)}"]);
                    fileName = $"garantii-{today:yyyyMMdd}";
                    break;
                }

            case AssetReportCodes.Intakes:
                {
                    var summary = await sender.Send(new GetAssetIntakeSummary(request.From, request.To), cancellationToken).ConfigureAwait(false);
                    var rows = summary.Rows.Select(r => (IReadOnlyList<string?>)[r.AcquisitionModeName, $"{r.AssetGroupCode} {r.AssetGroupName}",
                        r.Assets.ToString(CultureInfo.InvariantCulture), ReportText.Money(r.Value)]).ToList();
                    rows.Add(["Total", null, summary.Assets.ToString(CultureInfo.InvariantCulture), ReportText.Money(summary.Value)]);
                    table = new ReportTable("Intrări de mijloace fixe în perioadă", "Intrari", [
                            new("mode", "Modul de obținere"), new("group", "Grupa"), new("assets", "Fișe", true), new("value", "Valoare de intrare", true),
                        ], rows, [$"Perioada: {ReportText.Day(summary.From)} – {ReportText.Day(summary.To)} (regimul contabil, fără preluarea inițială)"]);
                    fileName = $"intrari-mf-{summary.From:yyyyMMdd}-{summary.To:yyyyMMdd}";
                    break;
                }

            case AssetReportCodes.DepreciationMonth:
                {
                    var month = request.PeriodMonth ?? new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
                    var report = await sender.Send(new GetDepreciationMonthReport(month, request.BookCode ?? AssetBooks.Book), cancellationToken)
                        .ConfigureAwait(false);
                    var rows = report.Groups.Select(g => (IReadOnlyList<string?>)[$"{g.Code} {g.Name}", ReportText.Money(g.Previous),
                        g.PreviousAssets.ToString(CultureInfo.InvariantCulture), ReportText.Money(g.Current), g.CurrentAssets.ToString(CultureInfo.InvariantCulture),
                        ReportText.Money(g.Difference)]).ToList();
                    rows.Add(["Total", ReportText.Money(report.Previous), report.PreviousAssets.ToString(CultureInfo.InvariantCulture), ReportText.Money(report.Current),
                        report.CurrentAssets.ToString(CultureInfo.InvariantCulture), ReportText.Money(report.Difference)]);
                    table = new ReportTable("Amortizarea lunii", "Amortizarea lunii", [
                            new("group", "Grupa"), new("previous", $"Amortizare {report.PreviousMonth:MM.yyyy}", true), new("previousAssets", "Fișe", true),
                            new("current", $"Amortizare {report.PeriodMonth:MM.yyyy}", true), new("currentAssets", "Fișe", true), new("difference", "Diferență", true),
                        ], rows, [$"Amortizarea înregistrată (netă de stornări), regimul {report.BookCode}, {report.PeriodMonth:MM.yyyy} față de {report.PreviousMonth:MM.yyyy}"]);
                    fileName = $"amortizarea-lunii-{report.BookCode}-{report.PeriodMonth:yyyyMM}";
                    break;
                }

            case AssetReportCodes.FullyDepreciated:
                {
                    var book = request.BookCode ?? AssetBooks.Book;
                    var rows = await sender.Send(new GetFullyDepreciatedAssets(book), cancellationToken).ConfigureAwait(false);
                    var values = rows.Any(r => r.Gross is not null);
                    List<ReportColumn> columns =
                    [
                        new("number", "Nr. inventar"), new("name", "Denumire"), new("group", "Grupa"), new("commissioning", "Data PIF"),
                        new("last", "Ultima lună amortizată"), new("location", "Locația"), new("responsible", "Responsabil"),
                    ];
                    if (values)
                    {
                        columns.Add(new("gross", "Valoare de intrare", true));
                        columns.Add(new("depreciation", "Amortizare cumulată", true));
                    }

                    var lines = rows.Select(r =>
                    {
                        var line = new List<string?>
                        {
                            r.InventoryNumber, r.Name, r.AssetGroupCode, r.CommissioningDate is { } c ? ReportText.Day(c) : null,
                            r.LastDepreciatedMonth?.ToString("MM.yyyy", CultureInfo.InvariantCulture), r.LocationName, r.ResponsibleName,
                        };
                        if (values)
                        {
                            line.Add(ReportText.Money(r.Gross));
                            line.Add(ReportText.Money(r.Depreciation));
                        }

                        return (IReadOnlyList<string?>)line;
                    }).ToList();
                    table = new ReportTable("Fișe amortizate complet, încă în folosință", "Amortizate complet", columns, lines,
                        [$"Fișele amortizate complet și neieșite, regimul {book}, la {ReportText.Day(today)}"]);
                    fileName = $"amortizate-complet-{today:yyyyMMdd}";
                    break;
                }

            case AssetReportCodes.DepreciationSheet:
                {
                    ReportChecks.Require(request.AssetId is > 0, "assetId", "Alegeți fișa.");
                    var book = request.BookCode ?? AssetBooks.Book;
                    var asset = await sender.Send(new GetAsset(request.AssetId!.Value), cancellationToken).ConfigureAwait(false);
                    var plan = await sender.Send(new GetAssetDepreciationPlan(request.AssetId.Value), cancellationToken).ConfigureAwait(false);
                    var rows = plan.Rows.Where(r => string.Equals(r.BookCode, book, StringComparison.Ordinal))
                        .Select(r => (IReadOnlyList<string?>)[r.PeriodMonth.ToString("MM.yyyy", CultureInfo.InvariantCulture),
                            r.MonthNo.ToString(CultureInfo.InvariantCulture), ReportText.Money(r.OpeningNet), ReportText.Money(r.Amount), ReportText.Money(r.ClosingNet),
                            r.IsSuspended ? "suspendată" : null]).ToList();
                    var years = plan.Years.Where(y => string.Equals(y.BookCode, book, StringComparison.Ordinal))
                        .Select(y => $"Anul {y.OperatingYear} ({y.FromMonth:MM.yyyy}–{y.ToMonth:MM.yyyy}): {ReportText.Money(y.Amount)}");
                    table = new ReportTable($"Fișa de amortizare {asset.InventoryNumber}", "Fisa de amortizare", [
                            new("month", "Luna"), new("no", "Nr.", true), new("opening", "Valoare rămasă la început", true), new("amount", "Amortizarea lunii", true),
                            new("closing", "Valoare rămasă la sfârșit", true), new("note", "Observații"),
                        ], rows,
                        [$"{asset.InventoryNumber} {asset.Name}, grupa {asset.AssetGroupCode} {asset.AssetGroupName}",
                            $"Regimul {book}" + (asset.CommissioningDate is { } pif ? $", pus în funcțiune la {ReportText.Day(pif)}" : string.Empty),
                            .. years]);
                    fileName = $"fisa-amortizare-{asset.InventoryNumber}-{book}";
                    break;
                }

            case AssetReportCodes.TaxDifferences:
                {
                    var report = await sender.Send(new GetTaxDepreciationDifferences(request.Year ?? today.Year), cancellationToken).ConfigureAwait(false);
                    static IReadOnlyList<string?> Line(string label, string? detail, TaxDepreciationAmountsDto a) =>
                        [label, detail, ReportText.Money(a.Book), ReportText.Money(a.Tax), ReportText.Money(a.NonDeductible), ReportText.Money(a.Deductible),
                            ReportText.Money(a.Difference)];
                    var rows = report.Groups.Select(g => Line($"{g.Code} {g.Name}", $"{g.Assets} fișe", g.Amounts)).ToList();
                    rows.Add(Line("Total", null, report.Total));
                    rows.AddRange(report.LimitedAssets.Select(a => Line($"{a.InventoryNumber} {a.Name}",
                        a.MonthlyCap is null ? $"cotă nedeductibilă {a.NonDeductibleShare}%" : $"plafon {ReportText.Money(a.MonthlyCap)}/lună, {a.CappedMonths} luni plafonate",
                        a.Amounts)));
                    table = new ReportTable($"Contabil vs fiscal {report.Year}", "Contabil vs fiscal", [
                            new("row", "Grupa / fișa"), new("detail", "Detaliu"), new("book", "Contabil", true), new("tax", "Fiscal", true),
                            new("nonDeductible", "Nedeductibil", true), new("deductible", "Deductibil", true), new("difference", "Deductibil − contabil", true),
                        ], rows,
                        [$"Amortizarea înregistrată în {report.Year}, lunile 1–{report.ThroughMonth}, din fișele de amortizare validate",
                            $"D101: rd. 28 (amortizarea contabilă) {ReportText.Money(report.D101Row28)}; rd. 11 (amortizarea fiscală) {ReportText.Money(report.D101Row11)}"]);
                    fileName = $"contabil-fiscal-{report.Year}";
                    break;
                }

            case var code when DisposalReportTables.Handles(code):
                (table, fileName) = await DisposalReportTables.BuildAsync(sender, request, cancellationToken).ConfigureAwait(false);
                break;
            case var code when RegisterReportTables.Handles(code):
                (table, fileName) = await RegisterReportTables.BuildAsync(sender, request, today, cancellationToken).ConfigureAwait(false);
                break;
            case var code when OperationReportTables.Handles(code):
                (table, fileName) = await OperationReportTables.BuildAsync(sender, request, today, cancellationToken).ConfigureAwait(false);
                break;

            default:
                throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["code"] = ["Raportul nu există."] });
        }

        return await exporter.ExportAsync(table, request.Format, fileName, today, cancellationToken).ConfigureAwait(false);
    }
}
