using Erp.Core.Contracts;
using Erp.Finance.Domain;
using FluentValidation;

namespace Erp.Finance.Application.Reporting;

/// <summary>Un rand al balantei in valuta (C5 3.2; Fin 1.24): pe cont si valuta, sumele in valuta si echivalentul in lei; soldurile debit − credit.</summary>
public sealed record CurrencyBalanceRowDto(string AccountCode, string AccountName, string CurrencyCode, string OpeningCurrency, string OpeningRon,
    string DebitCurrency, string CreditCurrency, string DebitRon, string CreditRon, string ClosingCurrency, string ClosingRon);

public sealed record CurrencyBalanceRecord(string AccountCode, string AccountName, string CurrencyCode, decimal OpeningCurrency, decimal OpeningRon,
    decimal DebitCurrency, decimal CreditCurrency, decimal DebitRon, decimal CreditRon);

/// <summary>Balanta de verificare descarcata in Excel sau PDF, cu aceiasi parametri ca ecranul (macheta c5-01).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportTrialBalance)]
public sealed record ExportTrialBalance(DateOnly From, DateOnly To, ReportFormat Format, byte Level = 3, int? ChartId = null, bool IncludeClosingEntries = true,
    string? AccountFilter = null, bool ByPartner = false, bool ByCostCenter = false, bool ByProject = false) : IQuery<ExportedFile>;

internal sealed class ExportTrialBalanceValidator : AbstractValidator<ExportTrialBalance>
{
    public ExportTrialBalanceValidator()
    {
        RuleFor(x => x.Format).IsInEnum();
        RuleFor(x => x.Level).InclusiveBetween((byte)1, (byte)3);
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From);
        RuleFor(x => x.AccountFilter).MaximumLength(20);
    }
}

/// <summary>Fisa contului descarcata (macheta c5-02): toate liniile perioadei, cel mult <see cref="MaxLines"/>.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportTrialBalance)]
public sealed record ExportAccountLedger(string AccountCode, DateOnly From, DateOnly To, ReportFormat Format, int? PartnerId = null, int? CostCenterId = null,
    int? ProjectId = null, bool IncludeClosingEntries = true) : IQuery<ExportedFile>
{
    public const int MaxLines = 50_000;
}

internal sealed class ExportAccountLedgerValidator : AbstractValidator<ExportAccountLedger>
{
    public ExportAccountLedgerValidator()
    {
        RuleFor(x => x.Format).IsInEnum();
        RuleFor(x => x.AccountCode).NotEmpty().MaximumLength(20);
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From);
    }
}

/// <summary>Cartea mare a lunii descarcata (C5 3.3: PDF lunar; si Excel).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportTrialBalance)]
public sealed record ExportGeneralLedger(int Year, int Month, ReportFormat Format) : IQuery<ExportedFile>;

internal sealed class ExportGeneralLedgerValidator : AbstractValidator<ExportGeneralLedger>
{
    public ExportGeneralLedgerValidator()
    {
        RuleFor(x => x.Format).IsInEnum();
        RuleFor(x => x.Year).InclusiveBetween(2000, 2100);
        RuleFor(x => x.Month).InclusiveBetween(1, 12);
    }
}

/// <summary>Balanta in valuta (C5 3.2; Fin 1.24): conturile cu linii in valuta, pe valuta, in anul financiar al perioadei.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportTrialBalance)]
public sealed record GetCurrencyBalance(DateOnly From, DateOnly To, string? AccountFilter = null) : IQuery<IReadOnlyList<CurrencyBalanceRowDto>>;

internal sealed class GetCurrencyBalanceValidator : AbstractValidator<GetCurrencyBalance>
{
    public GetCurrencyBalanceValidator()
    {
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From);
        RuleFor(x => x.AccountFilter).MaximumLength(20);
    }
}

/// <summary>Balanta in valuta descarcata.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportTrialBalance)]
public sealed record ExportCurrencyBalance(DateOnly From, DateOnly To, ReportFormat Format, string? AccountFilter = null) : IQuery<ExportedFile>;

internal sealed class ExportCurrencyBalanceValidator : AbstractValidator<ExportCurrencyBalance>
{
    public ExportCurrencyBalanceValidator()
    {
        RuleFor(x => x.Format).IsInEnum();
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From);
        RuleFor(x => x.AccountFilter).MaximumLength(20);
    }
}

/// <summary>
/// Tabelele rapoartelor descarcate, pentru motorul comun de export al Nucleului (02.01 3.5: Excel, CSV, PDF cu antetul firmei), din aceleasi date ca
/// ecranele (un singur calcul, C5 regula 1). Sumele in format invariant, ca la celelalte rapoarte; randurile de sold si de total sunt valori ale serverului.
/// </summary>
public static class ReportTables
{
    private static readonly ReportColumn[] BalanceAmounts =
    [
        new("openingDebit", "SI debit", true), new("openingCredit", "SI credit", true), new("priorDebit", "Rulaje prec. debit", true),
        new("priorCredit", "Rulaje prec. credit", true), new("periodDebit", "Rulaje perioadă debit", true), new("periodCredit", "Rulaje perioadă credit", true),
        new("totalDebit", "Total sume debit", true), new("totalCredit", "Total sume credit", true), new("closingDebit", "SF debit", true),
        new("closingCredit", "SF credit", true),
    ];

    public static ReportTable TrialBalance(TrialBalanceDto balance, bool withDimension, bool alternative)
    {
        ArgumentNullException.ThrowIfNull(balance);
        List<ReportColumn> columns = [new("account", "Cont"), new("name", "Denumire")];
        if (withDimension)
        {
            columns.Add(new("dimension", "Dimensiune"));
        }

        columns.AddRange(BalanceAmounts);
        List<IReadOnlyList<string?>> rows = [.. balance.Rows.Select(r => Values(r, withDimension))];
        rows.Add(Values(balance.Total with { AccountCode = "" }, withDimension));
        return new ReportTable("Balanța de verificare", "Balanta", columns, rows,
        [
            $"Perioada {Day(balance.From)} – {Day(balance.To)}; anul financiar început la {Day(balance.YearStart)}",
            alternative ? "Plan de conturi alternativ" : "Planul de conturi românesc",
        ]);
    }

    public static ReportTable AccountLedger(AccountLedgerDto ledger, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ReportColumn[] columns =
        [
            new("date", "Data"), new("entry", "Nota"), new("document", "Document"), new("account", "Cont"), new("description", "Explicații"),
            new("dimensions", "Partener / dimensiuni"), new("debit", "Debit", true), new("credit", "Credit", true), new("balance", "Sold (D − C)", true),
        ];
        List<IReadOnlyList<string?>> rows = [Info($"Sold inițial la {Day(from)}", ledger.Opening)];
        rows.AddRange(ledger.Lines.Select(l => (IReadOnlyList<string?>)
        [
            Day(l.AccountingDate), l.DisplayNumber, l.SourceDocumentNumber ?? l.SourceDocumentType, l.AccountCode, l.Description,
            string.Join(" · ", new[] { l.PartnerName, l.CostCenterCode, l.ProjectCode }.Where(v => v is not null)), Nonzero(l.Debit), Nonzero(l.Credit), l.Balance,
        ]));
        rows.Add([null, null, null, null, "Rulaje perioadă", null, ledger.PeriodDebit, ledger.PeriodCredit, null]);
        rows.Add(Info($"Sold final la {Day(to)}", ledger.Closing));
        return new ReportTable($"Fișa contului {ledger.AccountCode} {ledger.AccountName}".TrimEnd(), "Fisa contului", columns, rows,
            [$"Perioada {Day(from)} – {Day(to)}; {ledger.LineCount} linii"]);

        static IReadOnlyList<string?> Info(string label, string balance) => [null, null, null, null, label, null, null, null, balance];
    }

    public static ReportTable GeneralLedger(IReadOnlyList<GeneralLedgerAccountDto> accounts, int year, int month)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ReportColumn[] columns = [new("account", "Cont"), new("line", "Denumire / cont corespondent"), new("debit", "Debit", true), new("credit", "Credit", true)];
        List<IReadOnlyList<string?>> rows = [];
        foreach (var a in accounts)
        {
            rows.Add([a.AccountCode, a.AccountName, null, null]);
            rows.Add([a.AccountCode, "Sold inițial", a.OpeningDebit, a.OpeningCredit]);
            rows.AddRange(a.Moves.Select(m => (IReadOnlyList<string?>)[a.AccountCode, m.CounterAccount, Nonzero(m.Debit), Nonzero(m.Credit)]));
            rows.Add([a.AccountCode, "Rulaje lunare", a.PeriodDebit, a.PeriodCredit]);
            rows.Add([a.AccountCode, "Sold final", a.ClosingDebit, a.ClosingCredit]);
        }

        return new ReportTable("Cartea mare", "Cartea mare", columns, rows, [$"Luna {month:00}.{year}"]);
    }

    public static ReportTable CurrencyBalance(IReadOnlyList<CurrencyBalanceRowDto> rows, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ReportColumn[] columns =
        [
            new("account", "Cont"), new("name", "Denumire"), new("currency", "Valuta"), new("openingCurrency", "SI valută", true), new("openingRon", "SI lei", true),
            new("debitCurrency", "Debit valută", true), new("creditCurrency", "Credit valută", true), new("debitRon", "Debit lei", true),
            new("creditRon", "Credit lei", true), new("closingCurrency", "SF valută", true), new("closingRon", "SF lei", true),
        ];
        return new ReportTable("Balanța în valută", "Balanta in valuta", columns, [.. rows.Select(r => (IReadOnlyList<string?>)[r.AccountCode, r.AccountName,
            r.CurrencyCode, r.OpeningCurrency, r.OpeningRon, r.DebitCurrency, r.CreditCurrency, r.DebitRon, r.CreditRon, r.ClosingCurrency, r.ClosingRon])],
            [$"Perioada {Day(from)} – {Day(to)}; soldurile debit − credit"]);
    }

    private static string Day(DateOnly day) => day.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private static string? Nonzero(string amount) => decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture) == 0 ? null : amount;

    private static List<string?> Values(TrialBalanceRowDto r, bool withDimension)
    {
        List<string?> values = [r.AccountCode, r.AccountName];
        if (withDimension)
        {
            var id = r.PartnerId ?? r.CostCenterId ?? r.ProjectId;
            values.Add(id is null ? null : $"#{id}");
        }

        values.AddRange([r.OpeningDebit, r.OpeningCredit, r.PriorDebit, r.PriorCredit, r.PeriodDebit, r.PeriodCredit, r.TotalDebit, r.TotalCredit, r.ClosingDebit,
            r.ClosingCredit]);
        return values;
    }

    internal static CurrencyBalanceRowDto Currency(CurrencyBalanceRecord r) => new(r.AccountCode, r.AccountName, r.CurrencyCode, Money.Format(r.OpeningCurrency),
        Money.Format(r.OpeningRon), Money.Format(r.DebitCurrency), Money.Format(r.CreditCurrency), Money.Format(r.DebitRon), Money.Format(r.CreditRon),
        Money.Format(r.OpeningCurrency + r.DebitCurrency - r.CreditCurrency), Money.Format(r.OpeningRon + r.DebitRon - r.CreditRon));
}
