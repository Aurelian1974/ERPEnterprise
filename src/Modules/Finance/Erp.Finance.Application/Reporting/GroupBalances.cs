using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Domain;
using FluentValidation;

namespace Erp.Finance.Application.Reporting;

public sealed record GroupCompanyDto(int Id, string Code, string Name);

/// <summary>Un cont al balantei de grup (macheta c5-05): soldul net pe fiecare firma, eliminarile si consolidatul (debit − credit), ca text.</summary>
public sealed record GroupBalanceRowDto(string AccountCode, string AccountName, IReadOnlyDictionary<int, string> ByCompany, string Eliminations, string Consolidated);

public sealed record GroupBalanceDto(int RunId, int ChartId, string ChartCode, int Year, int Month, bool IsFinal, DateTime RunAt, IReadOnlyList<GroupCompanyDto> Companies,
    IReadOnlyList<GroupBalanceRowDto> Rows);

/// <summary>O diferenta intra-grup (C5 3.7): perechea de conturi, firmele, sumele de pe fiecare parte si diferenta.</summary>
public sealed record IntercompanyDifferenceDto(int PairId, string PairName, int FirstCompanyId, string FirstCompanyCode, int SecondCompanyId, string SecondCompanyCode,
    string FirstAmount, string SecondAmount, string Difference);

public sealed record GroupLine(int CompanyId, byte Kind, string AccountCode, string AccountName, decimal DebitRon, decimal CreditRon);

/// <summary>
/// Un document care explica o diferenta intra-grup (C5.4b): partea (1 prima firma, contul debitor; 2 a doua firma, contul creditor), nota, data,
/// numarul documentului sursa, suma si daca are pereche pe cealalta parte (acelasi numar de document si aceeasi suma). Documentele fara pereche
/// explica diferenta (factura in tranzit, inregistrata doar de o firma).
/// </summary>
public sealed record IntercompanyDocumentDto(byte Side, string CompanyCode, long EntryId, int? Number, DateOnly AccountingDate, string? SourceDocumentNumber,
    string? Description, string Amount, bool Matched);

public sealed record IntercompanyDocument(byte Side, string CompanyCode, long EntryId, int? Number, DateTime AccountingDate, string? SourceDocumentNumber,
    string? Description, decimal Amount);

/// <summary>Balanta de grup prin fin.usp_GroupBalance_*, fin.usp_Intercompany_Differences, fin.usp_IntercompanyPair_Save (NET-06).</summary>
public interface IGroupBalanceStore
{
    Task<int> RunAsync(int chartId, int year, int month, bool final, int userId, CancellationToken ct);

    Task<(int ChartId, string ChartCode, int Year, int Month, bool IsFinal, DateTime RunAt, IReadOnlyList<GroupCompanyDto> Companies, IReadOnlyList<GroupLine> Lines)?>
        GetAsync(int runId, CancellationToken ct);

    Task<IReadOnlyList<IntercompanyDifferenceDto>> DifferencesAsync(int chartId, int year, int month, CancellationToken ct);

    Task<int> SavePairAsync(int chartId, string name, int firstAccountId, int secondAccountId, int userId, CancellationToken ct);

    Task<IReadOnlyList<IntercompanyDocument>> DifferenceDocumentsAsync(int chartId, int year, int month, int pairId, int firstCompanyId, int secondCompanyId,
        CancellationToken ct);
}

/// <summary>Potrivirea documentelor celor doua parti (C5.4b): acelasi numar de document sursa (fara majuscule) si aceeasi suma, fiecare o data.</summary>
public static class IntercompanyMatching
{
    public static IReadOnlyList<IntercompanyDocumentDto> Match(IReadOnlyList<IntercompanyDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        static string? Key(IntercompanyDocument d) => string.IsNullOrWhiteSpace(d.SourceDocumentNumber) ? null : d.SourceDocumentNumber.Trim().ToUpperInvariant();
        var open = documents.Where(d => d.Side == 2 && Key(d) is not null).ToList();
        var matched = new HashSet<IntercompanyDocument>();
        foreach (var first in documents.Where(d => d.Side == 1 && Key(d) is not null))
        {
            var other = open.FirstOrDefault(o => string.Equals(Key(o), Key(first), StringComparison.Ordinal) && o.Amount == first.Amount);
            if (other is not null)
            {
                open.Remove(other);
                matched.Add(first);
                matched.Add(other);
            }
        }

        return documents.Select(d => new IntercompanyDocumentDto(d.Side, d.CompanyCode, d.EntryId, d.Number, DateOnly.FromDateTime(d.AccountingDate), d.SourceDocumentNumber,
            d.Description, Money.Format(d.Amount), matched.Contains(d))).OrderBy(d => d.Matched).ThenBy(d => d.AccountingDate).ThenBy(d => d.EntryId).ToList();
    }
}

/// <summary>Ruleaza balanta de grup (C5 4.3): previzualizare oricand, finala doar cu luna inchisa la toate firmele (51979) si maparea completa (51980).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportGroup)]
[Audited("Fin.GroupBalance.Run")]
public sealed record RunGroupBalance(int ChartId, int Year, int Month, bool Final) : ICommand<int>;

internal sealed class RunGroupBalanceValidator : AbstractValidator<RunGroupBalance>
{
    public RunGroupBalanceValidator() => RuleFor(x => x.Month).InclusiveBetween(1, 12);
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportGroup)]
public sealed record GetGroupBalance(int RunId) : IQuery<GroupBalanceDto>;

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportGroup)]
public sealed record GetIntercompanyDifferences(int ChartId, int Year, int Month) : IQuery<IReadOnlyList<IntercompanyDifferenceDto>>;

/// <summary>Documentele care explica o diferenta intra-grup (C5.4b), cele fara pereche intai.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportGroup)]
public sealed record GetIntercompanyDifferenceDocuments(int ChartId, int Year, int Month, int PairId, int FirstCompanyId, int SecondCompanyId)
    : IQuery<IReadOnlyList<IntercompanyDocumentDto>>;

/// <summary>
/// Exportul rularii in formatul companiei-mame (C5.4b): Excel / CSV / PDF cu un rand pe cont, o coloana pe firma, eliminarile si consolidatul.
/// Varianta pe randurile companiei-mame este raportul definit cu coloane pe firme (C5.1b).
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportGroup)]
public sealed record ExportGroupBalance(int RunId, ReportFormat Format) : IQuery<ExportedFile>;

/// <summary>O pereche de eliminare: primul cont cu sold debitor (creanta, cheltuiala), al doilea cu sold creditor (datoria, venitul).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportGroup)]
[Audited("Fin.GroupBalance.Pair")]
public sealed record SaveIntercompanyPair(int ChartId, string Name, int FirstAccountId, int SecondAccountId) : ICommand<int>;

internal sealed class GroupBalanceHandlers(IGroupBalanceStore store, ICurrentContext context, IAuditScope audit, IReportExporter exporter) :
    ICommandHandler<RunGroupBalance, int>, IQueryHandler<GetGroupBalance, GroupBalanceDto>,
    IQueryHandler<GetIntercompanyDifferences, IReadOnlyList<IntercompanyDifferenceDto>>, ICommandHandler<SaveIntercompanyPair, int>,
    IQueryHandler<GetIntercompanyDifferenceDocuments, IReadOnlyList<IntercompanyDocumentDto>>, IQueryHandler<ExportGroupBalance, ExportedFile>
{
    public async Task<int> Handle(RunGroupBalance request, CancellationToken cancellationToken)
    {
        var id = await store.RunAsync(request.ChartId, request.Year, request.Month, request.Final, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.GroupBalanceRun", id, request);
        return id;
    }

    public async Task<GroupBalanceDto> Handle(GetGroupBalance request, CancellationToken cancellationToken)
    {
        var r = await store.GetAsync(request.RunId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_REPORT_NOT_FOUND", "Rularea nu există.");
        var rows = r.Lines.GroupBy(l => (l.AccountCode, l.AccountName)).OrderBy(g => g.Key.AccountCode, StringComparer.Ordinal).Select(g =>
        {
            var byCompany = g.Where(l => l.Kind == 1).GroupBy(l => l.CompanyId).ToDictionary(c => c.Key, c => Money.Format(c.Sum(l => l.DebitRon - l.CreditRon)));
            var eliminations = g.Where(l => l.Kind == 2).Sum(l => l.DebitRon - l.CreditRon);
            return new GroupBalanceRowDto(g.Key.AccountCode, g.Key.AccountName, byCompany, Money.Format(eliminations), Money.Format(g.Sum(l => l.DebitRon - l.CreditRon)));
        }).ToList();
        return new GroupBalanceDto(request.RunId, r.ChartId, r.ChartCode, r.Year, r.Month, r.IsFinal, r.RunAt, r.Companies, rows);
    }

    public Task<IReadOnlyList<IntercompanyDifferenceDto>> Handle(GetIntercompanyDifferences request, CancellationToken cancellationToken) =>
        store.DifferencesAsync(request.ChartId, request.Year, request.Month, cancellationToken);

    public async Task<IReadOnlyList<IntercompanyDocumentDto>> Handle(GetIntercompanyDifferenceDocuments request, CancellationToken cancellationToken) =>
        IntercompanyMatching.Match(await store.DifferenceDocumentsAsync(request.ChartId, request.Year, request.Month, request.PairId, request.FirstCompanyId,
            request.SecondCompanyId, cancellationToken).ConfigureAwait(false));

    public async Task<ExportedFile> Handle(ExportGroupBalance request, CancellationToken cancellationToken)
    {
        var run = await Handle(new GetGroupBalance(request.RunId), cancellationToken).ConfigureAwait(false);
        var table = new ReportTable($"Balanța de grup {run.ChartCode}", "Balanta de grup",
            [
                new ReportColumn("account", "Cont"), new ReportColumn("name", "Denumire"),
                .. run.Companies.Select(c => new ReportColumn($"c{c.Id}", c.Code, true)),
                new ReportColumn("eliminations", "Eliminări", true), new ReportColumn("consolidated", "Consolidat", true),
            ],
            run.Rows.Select(r => (IReadOnlyList<string?>)[r.AccountCode, r.AccountName, .. run.Companies.Select(c => r.ByCompany.GetValueOrDefault(c.Id, "0.00")),
                r.Eliminations, r.Consolidated]).ToList(),
            [string.Create(CultureInfo.InvariantCulture, $"Luna {run.Month:00}.{run.Year}, {(run.IsFinal ? "rulare finală" : "previzualizare")}, sold debitor - creditor")]);
        var end = new DateOnly(run.Year, run.Month, 1).AddMonths(1).AddDays(-1);
        return await exporter.ExportAsync(table, request.Format, string.Create(CultureInfo.InvariantCulture, $"BalantaGrup_{run.ChartCode}_{run.Year}-{run.Month:00}"), end,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> Handle(SaveIntercompanyPair request, CancellationToken cancellationToken)
    {
        var id = await store.SavePairAsync(request.ChartId, request.Name.Trim(), request.FirstAccountId, request.SecondAccountId, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Fin.IntercompanyPair", id, request);
        return id;
    }
}
