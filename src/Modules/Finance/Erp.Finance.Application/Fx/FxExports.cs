using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain;
using FluentValidation;

namespace Erp.Finance.Application.Fx;

// Exporturile rapoartelor multivaluta (F4 „Raman de facut” 1; RAMAS 2.7): reevaluarea (f4-01), diferentele de curs (f4-02) si pozitia valutara (f4-03),
// prin motorul comun al Nucleului (Excel, CSV, PDF cu antetul firmei), din aceleasi date ca ecranele (aceiasi handler-i, un singur calcul).

/// <summary>Rularea de reevaluare descarcata (macheta f4-01): o linie pe element, apoi totalurile pe moneda.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.FxView)]
public sealed record ExportFxRevaluation(int Id, ReportFormat Format) : IQuery<ExportedFile>;

/// <summary>Diferentele de curs realizate descarcate, cu aceleasi filtre ca ecranul (macheta f4-02).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.FxView)]
public sealed record ExportFxDifferences(ReportFormat Format, DateOnly? From = null, DateOnly? To = null, byte? Source = null, string? CurrencyCode = null,
    int? PartnerId = null, string? Search = null) : IQuery<ExportedFile>;

/// <summary>Pozitia valutara descarcata (macheta f4-03): elementele fiecarei monede, apoi randul ei de total.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.FxView)]
public sealed record ExportFxExposure(ReportFormat Format, DateOnly? AsOf = null, bool? IncludeAdvances = null) : IQuery<ExportedFile>;

internal sealed class ExportFxRevaluationValidator : AbstractValidator<ExportFxRevaluation>
{
    public ExportFxRevaluationValidator() => RuleFor(x => x.Format).IsInEnum();
}

internal sealed class ExportFxDifferencesValidator : AbstractValidator<ExportFxDifferences>
{
    public ExportFxDifferencesValidator()
    {
        RuleFor(x => x.Format).IsInEnum();
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From!.Value).When(x => x.From is not null && x.To is not null);
        RuleFor(x => x.CurrencyCode).MaximumLength(3);
        RuleFor(x => x.Search).MaximumLength(100);
    }
}

internal sealed class ExportFxExposureValidator : AbstractValidator<ExportFxExposure>
{
    public ExportFxExposureValidator() => RuleFor(x => x.Format).IsInEnum();
}

internal sealed class FxExportHandlers(IFxRevaluationStore revaluations, IFxReportStore reports, IExchangeRateProvider rates, IFinanceSettings settings,
    IPrecisionService precision, ICurrentContext context, TimeProvider time, IReportExporter exporter) :
    IQueryHandler<ExportFxRevaluation, ExportedFile>, IQueryHandler<ExportFxDifferences, ExportedFile>, IQueryHandler<ExportFxExposure, ExportedFile>
{
    public async Task<ExportedFile> Handle(ExportFxRevaluation request, CancellationToken cancellationToken)
    {
        var run = await new GetFxRevaluationHandler(revaluations, context).Handle(new GetFxRevaluation(request.Id, AllLines: true), cancellationToken).ConfigureAwait(false);
        return await exporter.ExportAsync(FxReportTables.Revaluation(run), request.Format, $"Reevaluare_{FileSafe(run.Number)}", run.RevaluationDate,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<ExportedFile> Handle(ExportFxDifferences request, CancellationToken cancellationToken)
    {
        var dto = await new GetFxDifferencesHandler(reports, context, time).Handle(new GetFxDifferences(request.From, request.To, request.Source,
            request.CurrencyCode, request.PartnerId, request.Search, All: true), cancellationToken).ConfigureAwait(false);
        return await exporter.ExportAsync(FxReportTables.Differences(dto), request.Format,
            string.Create(CultureInfo.InvariantCulture, $"DiferenteCurs_{dto.From:yyyy-MM-dd}_{dto.To:yyyy-MM-dd}"), dto.To, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ExportedFile> Handle(ExportFxExposure request, CancellationToken cancellationToken)
    {
        var dto = await new GetFxExposureHandler(reports, rates, settings, precision, context, time).Handle(new GetFxExposure(request.AsOf, request.IncludeAdvances),
            cancellationToken).ConfigureAwait(false);
        return await exporter.ExportAsync(FxReportTables.Exposure(dto), request.Format,
            string.Create(CultureInfo.InvariantCulture, $"PozitieValutara_{dto.AsOf:yyyy-MM-dd}"), dto.AsOf, cancellationToken).ConfigureAwait(false);
    }

    private static string FileSafe(string value) => string.Concat(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
}

/// <summary>Tabelele exporturilor multivaluta: valorile ecranelor, cu etichetele lor; sumele in format invariant, ca la celelalte rapoarte.</summary>
public static class FxReportTables
{
    public static ReportTable Revaluation(FxRunDto run)
    {
        ArgumentNullException.ThrowIfNull(run);
        ReportColumn[] columns =
        [
            new("element", "Element"), new("partner", "Partener"), new("document", "Document"), new("currency", "Moneda"),
            new("amount", "Sumă în valută", true), new("rate", "Curs", true), new("before", "Valoare înainte", true), new("after", "Valoare nouă", true),
            new("difference", "Diferență", true), new("account", "Cont"), new("counter", "Cont corespondent"),
        ];
        List<IReadOnlyList<string?>> rows = [.. run.Lines.Select(l => (IReadOnlyList<string?>)
        [
            l.IsCorrection ? "Corecție (plată cu dată în luna reevaluată)" : l.ElementKind == 2 ? "Cont de trezorerie" : l.Role == PartnerRole.Supplier ? "Furnizor" : "Client",
            l.PartnerName, l.DocumentNo, l.CurrencyCode, l.ForeignAmount, l.Rate, l.IsCorrection ? null : l.CarryingAmountRon,
            l.IsCorrection ? null : l.RevaluedAmountRon, l.DifferenceRon, l.GlAccountCode, l.CounterGlAccountCode,
        ])];
        rows.AddRange(run.Currencies.Select(c => (IReadOnlyList<string?>)
        [
            $"Total monedă (câștig {c.GainRon}, pierdere {c.LossRon})", null, null, c.CurrencyCode, c.ForeignAmount, null, c.CarryingAmountRon,
            c.RevaluedAmountRon, null, null, null,
        ]));
        var status = run.Status switch { FxRunStatus.Validated => "validată", FxRunStatus.Reversed => "stornată", _ => "ciornă" };
        return new ReportTable($"Reevaluare valutară {run.Number}", "Reevaluare", columns, rows,
        [
            string.Create(CultureInfo.InvariantCulture, $"Luna {run.PeriodMonth:00}.{run.PeriodYear}, rulare {status}; data reevaluării {Day(run.RevaluationDate)}, cursuri BNR din {Day(run.RateDate)}"),
            string.Join("; ", run.Rates.Select(r => $"{r.CurrencyCode} {r.Rate}" + (r.Multiplier == 1 ? "" : $" / {r.Multiplier}"))),
            $"Câștig {run.TotalGainRon} RON, pierdere {run.TotalLossRon} RON",
        ]);
    }

    public static ReportTable Differences(FxDifferencesDto differences)
    {
        ArgumentNullException.ThrowIfNull(differences);
        ReportColumn[] columns =
        [
            new("date", "Data"), new("source", "Sursa"), new("partner", "Partener"), new("document", "Document"), new("counterDocument", "Document pereche"),
            new("currency", "Moneda"), new("amount", "Suma în valută", true), new("carrying", "Valoare contabilă", true),
            new("settlement", "Valoare la decontare", true), new("difference", "Diferență", true), new("account", "Cont"), new("note", "Observații"),
        ];
        var rows = differences.Items.Select(d => (IReadOnlyList<string?>)
        [
            Day(d.DifferenceDate), Source(d.Source), d.Source == 2 ? $"{d.CounterAccountCode} → {d.AccountCode}" : d.PartnerName, d.DocumentNo,
            d.CounterDocumentNo, d.CurrencyCode, d.ForeignAmount, d.CarryingAmountRon, d.SettlementAmountRon, d.DifferenceRon, d.GlAccountCode,
            string.Join(", ", new[] { d.IsCorrection ? "corecție reevaluare" : null, d.IsReversal ? "stornare" : null, d.IsIndexed ? "indexată" : null }
                .Where(x => x is not null)),
        ]).ToList();
        return new ReportTable("Diferențe de curs", "Diferente curs", columns, rows,
        [
            $"Perioada {Day(differences.From)} – {Day(differences.To)}",
            $"Câștiguri {differences.GainRon} RON, pierderi {differences.LossRon} RON, net {differences.NetRon} RON, corecții {differences.CorrectionsRon} RON",
            string.Join("; ", differences.Accounts.Select(a => $"{a.GlAccountCode}: {a.DifferenceRon}")),
        ]);
    }

    public static ReportTable Exposure(FxExposureDto exposure)
    {
        ArgumentNullException.ThrowIfNull(exposure);
        ReportColumn[] columns =
        [
            new("currency", "Moneda"), new("category", "Categoria"), new("name", "Element"), new("description", "Detalii"), new("due", "Scadența"),
            new("amount", "Suma în valută", true), new("rate", "Curs", true), new("ron", "În lei", true), new("impact", "Impact la +1%", true),
        ];
        List<IReadOnlyList<string?>> rows = [];
        foreach (var c in exposure.Currencies)
        {
            rows.AddRange(c.Items.Select(i => (IReadOnlyList<string?>)
                [c.CurrencyCode, Category(i.Category), i.Name, i.Description, i.DueDate is { } due ? Day(due) : null, i.Amount, null, i.ValueRon, null]));
            rows.Add([c.CurrencyCode, "Poziție netă", $"Conturi și case {c.Treasury}; creanțe {c.Receivables}; efecte {c.Papers}; datorii {c.Payables}", null, null,
                c.Net, c.Rate, c.NetRon, c.ImpactOnePercentRon]);
        }

        return new ReportTable("Poziția valutară", "Pozitie valutara", columns, rows,
        [
            $"La data {Day(exposure.AsOf)}; avansuri {(exposure.IncludesAdvances ? "incluse" : "neincluse")}; activele cu plus, pasivele cu minus",
            exposure.TotalRon is null ? "Total în lei: lipsește cursul unei monede" : $"Total în lei {exposure.TotalRon} RON, impact la +1% {exposure.TotalImpactRon} RON",
        ]);
    }

    private static string Source(byte source) => source switch
    {
        2 => "Schimb valutar",
        3 => "Ieșire din cont",
        4 => "Indexare la plată",
        _ => "Alocare",
    };

    private static string Category(byte category) => category switch
    {
        1 => "Conturi și case",
        2 => "Creanțe",
        3 => "Efecte",
        _ => "Datorii",
    };

    private static string Day(DateOnly day) => day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}
