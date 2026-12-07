using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Periods;
using Erp.Finance.Domain;
using FluentValidation;

namespace Erp.Finance.Application.Periods;

// ---------- Raportul de inchidere a lunii (macheta c3-02; Fin 1.28) ----------

/// <summary>
/// Raportul de inchidere a lunii (C3 4.1, macheta c3-02): ultima rulare a listei de verificari, cu fiecare pas (gravitatea, rezultatul,
/// rezumatul, trecerea cu motiv si cine a trecut) si problemele lui, prin motorul comun de rapoarte (PDF, Excel, CSV).
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PeriodView)]
public sealed record ExportCloseRun(int PeriodId, ReportFormat Format) : IQuery<ExportedFile>;

internal sealed class CloseReportHandlers(IPeriodCloseStore store, IReportExporter exporter, IYearStepStore years, ICurrentContext context) :
    IQueryHandler<ExportCloseRun, ExportedFile>, IQueryHandler<GetYearCloseSteps, YearCloseStepsDto>
{
    public async Task<ExportedFile> Handle(ExportCloseRun request, CancellationToken cancellationToken)
    {
        var period = await store.PeriodAsync(context.CompanyId, request.PeriodId, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("FIN_PERIOD_NOT_FOUND", "Perioada nu există.");
        var run = await store.LatestAsync(context.CompanyId, request.PeriodId, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("FIN_CLOSE_RUN_NOT_FOUND", "Lista de verificări a lunii nu a fost rulată.");
        return await exporter.ExportAsync(CloseReport.Table(run, period.Start, period.Status), request.Format,
            string.Create(CultureInfo.InvariantCulture, $"Inchiderea_{period.Start:yyyy-MM}"), period.End, cancellationToken).ConfigureAwait(false);
    }

    public async Task<YearCloseStepsDto> Handle(GetYearCloseSteps request, CancellationToken cancellationToken) =>
        await years.StepDatesAsync(context.CompanyId, request.Year, cancellationToken).ConfigureAwait(false)
        ?? throw ErpException.NotFound("FIN_FISCAL_YEAR_NOT_FOUND", "Anul financiar nu există.");
}

/// <summary>Tabelul raportului de inchidere: un rand pe pas, urmat de randurile problemelor lui.</summary>
public static class CloseReport
{
    public static readonly IReadOnlyList<ReportColumn> Columns =
    [
        new("step", "Pas"), new("severity", "Gravitate"), new("outcome", "Rezultat"), new("details", "Detalii"), new("amount", "Sumă", true),
        new("override", "Trecut cu motivul"), new("by", "De către"),
    ];

    public static ReportTable Table(CloseRunDto run, DateOnly month, PeriodState status)
    {
        ArgumentNullException.ThrowIfNull(run);
        List<IReadOnlyList<string?>> rows = [];
        foreach (var s in run.Steps)
        {
            rows.Add([s.Name, s.Severity == CloseCheckSeverity.Warning ? "avertisment" : s.AllowOverride ? "blocant" : "blocant, fără trecere",
                Outcome(s), s.Summary, null, s.OverrideReason, s.OverriddenByName]);
            rows.AddRange(s.Issues.Select(i => (IReadOnlyList<string?>)["", "", "", i.DocumentRef is null ? i.Message : $"{i.Message} ({i.DocumentRef})",
                i.Amount is { } a ? Money.Format(a) : null, null, null]));
        }

        var state = status switch
        {
            PeriodState.Open => "deschisă",
            PeriodState.SoftClosed => "închisă operativ",
            PeriodState.Closed => "închisă",
            _ => "blocată",
        };
        return new ReportTable(string.Create(CultureInfo.InvariantCulture, $"Raportul de închidere a lunii {month:MM.yyyy}"), "Inchidere", Columns, rows,
        [
            $"Luna: {month.ToString("MM.yyyy", CultureInfo.InvariantCulture)} ({state})",
            $"Lista rulată la {run.StartedAt.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)} (UTC) de {run.StartedByName ?? "—"}",
            run.CanClose ? "Luna se poate închide: niciun pas blocant netrecut." : "Luna nu se poate închide: are pași blocanți netrecuți.",
        ]);
    }

    private static string Outcome(CloseStepDto s) => s.Outcome switch
    {
        CloseCheckOutcome.Ok => "în regulă",
        CloseCheckOutcome.Failed when s.OverrideReason is not null => "trecut cu motiv",
        CloseCheckOutcome.Failed => "eșuat",
        _ => "nerulat",
    };
}

// ---------- Datele pasilor anului (macheta c3-05; Fin 1.28) ----------

/// <summary>Datele (UTC) la care s-au facut pasii inchiderii anului; null = pas nefacut.</summary>
public sealed record YearCloseStepsDto(DateTime? ProfitTaxPostedAt, DateTime? ReservePostedAt, DateTime? LastMonthClosedAt, DateTime? ClosedAt,
    DateTime? AppropriatedAt, DateTime? LockedAt);

/// <summary>Datele pasilor anului prin fin.usp_FiscalYear_StepDates; null cand anul nu exista.</summary>
public interface IYearStepStore
{
    Task<YearCloseStepsDto?> StepDatesAsync(int companyId, int year, CancellationToken ct);
}

/// <summary>Pasii inchiderii anului cu datele lor (C3 3.6; macheta c3-05).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PeriodView)]
public sealed record GetYearCloseSteps(int Year) : IQuery<YearCloseStepsDto>;

// ---------- Soldurile initiale din Excel (C3 3.7; macheta c3-05; Fin 1.28) ----------

/// <summary>Foaia de import a balantei de deschidere (C3 3.7 pasul 2): contul, partenerul (cod sau cod fiscal), moneda si cele sase sume.</summary>
public static class OpeningBalanceSheet
{
    public const string SheetName = "Balanta de deschidere";
    public const int MaxRows = 20_000;

    public static readonly IReadOnlyList<SpreadsheetColumn> Columns =
    [
        new("Account", "Cont", true, "4111"),
        new("Partner", "Partener (cod sau cod fiscal)", false, "RO11223344"),
        new("Currency", "Moneda", false, ""),
        new("AmountCurrency", "Suma în valută", false, ""),
        new("OpeningDebit", "Sold inițial debit", false, "1000.00"),
        new("OpeningCredit", "Sold inițial credit", false, "0"),
        new("TurnoverDebit", "Rulaje debit", false, "500.00"),
        new("TurnoverCredit", "Rulaje credit", false, "300.00"),
        new("ClosingDebit", "Sold final debit", false, "1200.00"),
        new("ClosingCredit", "Sold final credit", false, "0"),
    ];

    /// <summary>O suma din foaie: goala = 0; virgula zecimala acceptata cand nu exista punct; fara separatori de mii.</summary>
    public static string? Amount(string? value)
    {
        var text = (value ?? "").Trim().Replace(" ", "", StringComparison.Ordinal);
        if (text.Length == 0)
        {
            return "0";
        }

        if (!text.Contains('.', StringComparison.Ordinal))
        {
            text = text.Replace(',', '.');
        }

        return Money.ParseOptional(text) is { } amount ? Money.Format(amount) : null;
    }
}

/// <summary>Sablonul Excel al balantei de deschidere.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.OpeningBalanceImport)]
public sealed record GetGlOpeningBalanceTemplate : IQuery<DownloadedFile>;

/// <summary>
/// Citeste balanta de deschidere din Excel (C3 3.7 pasii 2–3) si o salveaza ca ciorna de import, cu aceleasi verificari ca importul din API
/// (fin.usp_OpeningBalanceImport_Save, 51914): randurile cu sume gresite sau cu partener necunoscut sunt refuzate cu numarul randului.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.OpeningBalanceImport)]
[Audited("Fin.OpeningBalance.Import")]
public sealed record ImportOpeningBalancesFromExcel(DateOnly StartDate, string FileName, string FileBase64) : ICommand<int>;

internal sealed class ImportOpeningBalancesFromExcelValidator : AbstractValidator<ImportOpeningBalancesFromExcel>
{
    public ImportOpeningBalancesFromExcelValidator()
    {
        RuleFor(x => x.StartDate).Must(d => d.Day == 1).WithMessage("Luna de start începe în prima zi.");
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(255);
        RuleFor(x => x.FileBase64).NotEmpty().WithMessage("Alegeți fișierul Excel.");
    }
}

internal sealed class OpeningBalanceExcelHandlers(ISpreadsheetFiles files, IOpeningBalanceStore store, ICurrentContext context, IAuditScope audit) :
    IQueryHandler<GetGlOpeningBalanceTemplate, DownloadedFile>, ICommandHandler<ImportOpeningBalancesFromExcel, int>
{
    private const int MaxFileBytes = 10 * 1024 * 1024;

    public Task<DownloadedFile> Handle(GetGlOpeningBalanceTemplate request, CancellationToken cancellationToken) =>
        Task.FromResult(new DownloadedFile("Balanta de deschidere.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            files.Write(OpeningBalanceSheet.SheetName, OpeningBalanceSheet.Columns, [OpeningBalanceSheet.Columns.Select(c => (string?)c.Example).ToList()], [])));

    public async Task<int> Handle(ImportOpeningBalancesFromExcel request, CancellationToken cancellationToken)
    {
        byte[] content;
        try
        {
            content = Convert.FromBase64String(request.FileBase64);
        }
        catch (FormatException)
        {
            throw File("Fișierul nu a putut fi citit.");
        }

        if (content.Length is 0 or > MaxFileBytes)
        {
            throw File("Fișierul este gol sau depășește 10 MB.");
        }

        var sheet = files.Read(OpeningBalanceSheet.SheetName, OpeningBalanceSheet.Columns, content);
        if (sheet.Count == 0 || sheet.Count > OpeningBalanceSheet.MaxRows)
        {
            throw File($"Fișierul nu are rânduri sau are peste {OpeningBalanceSheet.MaxRows} de rânduri.");
        }

        var keys = sheet.Select(r => (r.Values[1] ?? "").Trim()).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var partners = keys.Count == 0 ? new Dictionary<string, (int? Id, bool Ambiguous)>(StringComparer.Ordinal)
            : await store.ResolvePartnersAsync(keys, cancellationToken).ConfigureAwait(false);
        var problems = new List<string>();
        var rows = new List<OpeningBalanceRowInput>();
        foreach (var r in sheet)
        {
            var key = (r.Values[1] ?? "").Trim();
            int? partner = null;
            if (key.Length > 0)
            {
                if (!partners.TryGetValue(key, out var p) || p.Id is null)
                {
                    problems.Add($"Rândul {r.RowNumber}: partenerul „{key}” nu există.");
                    continue;
                }

                if (p.Ambiguous)
                {
                    problems.Add($"Rândul {r.RowNumber}: codul fiscal „{key}” are mai mulți parteneri; scrieți codul partenerului.");
                    continue;
                }

                partner = p.Id;
            }

            var amounts = Enumerable.Range(4, 6).Select(i => OpeningBalanceSheet.Amount(r.Values[i])).ToList();
            var currency = string.IsNullOrWhiteSpace(r.Values[2]) ? null : r.Values[2]!.Trim().ToUpperInvariant();
            var inCurrency = currency is null ? null : OpeningBalanceSheet.Amount(r.Values[3]);
            if (amounts.Any(a => a is null) || (currency is not null && inCurrency is null))
            {
                problems.Add($"Rândul {r.RowNumber}: o sumă nu e un număr.");
                continue;
            }

            rows.Add(new OpeningBalanceRowInput(r.RowNumber, (r.Values[0] ?? "").Trim(), partner, currency, inCurrency, amounts[0]!, amounts[1]!, amounts[2]!, amounts[3]!,
                amounts[4]!, amounts[5]!));
        }

        if (problems.Count > 0)
        {
            throw File(string.Join(" ", problems.Take(20)) + (problems.Count > 20 ? $" (încă {problems.Count - 20})" : ""));
        }

        var id = await store.SaveAsync(context.CompanyId, request.StartDate, request.FileName, rows, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.OpeningBalanceImport", id, new { request.StartDate, request.FileName, Rows = rows.Count });
        return id;
    }

    private static ErpValidationException File(string message) => new(new Dictionary<string, string[]> { ["file"] = [message] });
}
