using Erp.Core.Contracts;
using Erp.Finance.Contracts.Reporting;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Reporting;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.Finance.Application.Reporting;

public sealed record ReportRowDto(string RowCode, string Label, string? Formula, bool IsTotal, byte Indent);

/// <summary>
/// O coloana configurabila a raportului (C5.1b): 1 perioada aleasa, 2 perioada de comparatie (anul precedent), 3 o luna calendaristica a anului
/// datei de sfarsit (MonthNumber), 4 o valoare de dimensiune (DimensionKind CC sau PR, cu codul), 5 o firma a grupului (CompanyId).
/// </summary>
public sealed record ReportColumnDto(string ColumnCode, string Label, byte Kind, byte? MonthNumber = null, string? DimensionKind = null, string? DimensionCode = null,
    int? CompanyId = null);

/// <summary>Un raport definit (C5 3.5): livrat (Kind 1) sau al clientului (Kind 2), cu randurile si coloanele lui (C5.1b).</summary>
public sealed record ReportDefinitionDto(int Id, string Code, string Name, byte Kind, int? ChartId, short Version, DateOnly? ValidFrom, DateOnly? ValidTo,
    byte[] RowVersion, IReadOnlyList<ReportRowDto> Rows, IReadOnlyList<ReportColumnDto>? Columns = null);

public sealed record ReportDefinitionItemDto(int Id, string Code, string Name, byte Kind, short Version, DateOnly? ValidFrom, DateOnly? ValidTo, int Rows);

public sealed record ReportDimension(int Id, string DimensionType, string Code);

public sealed record ReportDefinitionData(ReportDefinitionDto Definition, IReadOnlyList<string> AccountCodes, IReadOnlyList<ReportDimension> Dimensions);

/// <summary>
/// Un rand calculat: valoarea pe perioada aleasa si pe perioada de comparatie (anul precedent), ca text; Values = valorile pe coloanele
/// rezultatului (C5.1b), in ordinea lor.
/// </summary>
public sealed record ReportResultRowDto(string RowCode, string Label, bool IsTotal, byte Indent, string? Current, string? Previous,
    IReadOnlyList<string?>? Values = null);

/// <summary>O coloana a rezultatului (C5.1b): perioada, firma si filtrul de dimensiune cu care s-a calculat.</summary>
public sealed record ReportResultColumnDto(string ColumnCode, string Label, DateOnly From, DateOnly To, int CompanyId, string? DimensionKind, string? DimensionCode);

public sealed record ReportResultDto(int DefinitionId, string Code, string Name, DateOnly From, DateOnly To, DateOnly? PreviousFrom, DateOnly? PreviousTo,
    IReadOnlyList<ReportResultRowDto> Rows, IReadOnlyList<ReportResultColumnDto>? Columns = null);

/// <summary>Un cont care a contribuit la o celula (C5.1b): functia pe conturi (SD, SC, SN, RD, RC), suma ei pe cont, perioada si firma, pentru fisa contului.</summary>
public sealed record ReportCellAccountDto(string AccountCode, string AccountName, string Measure, string Amount, DateOnly From, DateOnly To, int CompanyId);

/// <summary>O firma pe care utilizatorul poate rula rapoarte (C5.1b), cu dimensiunile ei.</summary>
public sealed record ReportCompany(int Id, string Code, string Name, IReadOnlyList<ReportDimension> Dimensions);

/// <summary>Rapoartele definite prin fin.usp_ReportDefinition_* (NET-06).</summary>
public interface IReportDefinitionStore
{
    Task<IReadOnlyList<ReportDefinitionItemDto>> ListAsync(int companyId, CancellationToken ct);

    Task<ReportDefinitionData?> GetAsync(int companyId, int? id, string? code, DateOnly? onDate, CancellationToken ct);

    Task<IReadOnlyList<string>> AccountCodesAsync(int companyId, int? chartId, CancellationToken ct);

    Task<int> SaveAsync(int companyId, int? id, byte[]? rowVersion, string code, string name, int? chartId, IReadOnlyList<ReportRowDto> rows,
        IReadOnlyList<ReportColumnDto> columns, int userId, CancellationToken ct);

    /// <summary>Firmele pe care utilizatorul are dreptul dat, cu dimensiunile lor (coloanele pe firme, C5.1b).</summary>
    Task<IReadOnlyList<ReportCompany>> CompaniesAsync(int userId, string permission, CancellationToken ct);
}

/// <summary>Filtrul de dimensiune al unei coloane (C5.1b): CC sau PR si codul valorii.</summary>
public sealed record ReportColumnFilter(string Kind, string Code);

/// <summary>
/// Motorul rapoartelor definite (C5 3.5, decizia 4): formulele se parseaza si se valideaza (51974), apoi se calculeaza peste balanta perioadei
/// (o citire cu notele de inchidere pentru solduri, una fara pentru rulaje; cu dimensiuni doar daca o formula are filtru), prin IBalanceQuery.
/// Functia DC (casarile, F40 coloana 4; 02.15 M7.5) citeste situatia activelor imobilizate din Mijloace fixe (IFixedAssetStatementQuery), numai daca
/// o formula o foloseste; fara modulul Mijloace fixe (sau cu filtru de dimensiune, pe care registrul nu il are) valoarea ei este 0.
/// </summary>
public sealed class ReportEngine(IBalanceQuery balances, IEnumerable<IFixedAssetStatementQuery> fixedAssets, IPrecisionService precision)
{
    public static IReadOnlyDictionary<string, FormulaNode> Validate(IReadOnlyList<ReportRowDto> rows, IReadOnlyCollection<string> accountCodes,
        bool requireAccounts = true)
    {
        ArgumentNullException.ThrowIfNull(rows);
        try
        {
            return ReportFormula.Validate(rows.Where(r => !string.IsNullOrWhiteSpace(r.Formula)).ToDictionary(r => r.RowCode, r => r.Formula!, StringComparer.Ordinal),
                accountCodes, requireAccounts);
        }
        catch (ReportFormulaException e)
        {
            throw new ErpException(ErpErrorKind.Validation, "FIN_REPORT_FORMULA_INVALID", e.Message);
        }
    }

    /// <summary>Formulele unei definitii de rulat: cele livrate (Kind 1) nu cer ca toate conturile legale sa existe in planul firmei.</summary>
    public static IReadOnlyDictionary<string, FormulaNode> Formulas(ReportDefinitionData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Validate(data.Definition.Rows, data.AccountCodes, data.Definition.Kind != 1);
    }

    public Task<IReadOnlyDictionary<string, decimal>> RunAsync(int companyId, ReportDefinitionData data, DateOnly from, DateOnly to, CancellationToken ct) =>
        RunAsync(companyId, data, from, to, null, null, ct);

    /// <summary>Cu precizia firmei deja rezolvata de apelant (mai multe formulare in acelasi calcul): fara inca o citire din baza.</summary>
    public Task<IReadOnlyDictionary<string, decimal>> RunAsync(int companyId, ReportDefinitionData data, DateOnly from, DateOnly to, PrecisionInfo amounts,
        CancellationToken ct) =>
        RunAsync(companyId, data, from, to, null, amounts, ct);

    /// <summary>Calculul pe o coloana (C5.1b): firma, perioada si filtrul de dimensiune al coloanei, adaugat fiecarei functii pe conturi.</summary>
    public Task<IReadOnlyDictionary<string, decimal>> RunAsync(int companyId, ReportDefinitionData data, DateOnly from, DateOnly to, ReportColumnFilter? filter,
        CancellationToken ct) =>
        RunAsync(companyId, data, from, to, filter, null, ct);

    private async Task<IReadOnlyDictionary<string, decimal>> RunAsync(int companyId, ReportDefinitionData data, DateOnly from, DateOnly to,
        ReportColumnFilter? filter, PrecisionInfo? known, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);
        var formulas = Formulas(data);
        var measure = await MeasureAsync(companyId, data, formulas.Values, from, to, filter, ct).ConfigureAwait(false);
        var amounts = known ?? await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        return ReportFormula.Evaluate(formulas, a => measure(a).Sum(m => m.Amount), amounts);
    }

    /// <summary>
    /// Conturile care au contribuit la o celula (C5.1b): pentru fiecare functie pe conturi a randului (si a randurilor referite), suma ei pe fiecare
    /// cont, fara cele nule.
    /// </summary>
    public async Task<IReadOnlyList<(string AccountCode, string AccountName, AccountMeasure Measure, decimal Amount)>> ContributionsAsync(int companyId,
        ReportDefinitionData data, string rowCode, DateOnly from, DateOnly to, ReportColumnFilter? filter, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);
        var formulas = Formulas(data);
        var nodes = ReportFormula.AccountNodes(formulas, rowCode);
        var measure = await MeasureAsync(companyId, data, nodes, from, to, filter, ct).ConfigureAwait(false);
        return nodes.SelectMany(n => measure(n).Select(m => (m.AccountCode, m.AccountName, n.Measure, m.Amount)))
            .GroupBy(x => (x.AccountCode, x.Measure)).Select(g => (g.Key.AccountCode, g.First().AccountName, g.Key.Measure, g.Sum(x => x.Amount)))
            .Where(x => x.Item4 != 0).OrderBy(x => x.AccountCode, StringComparer.Ordinal).ToList();
    }

    private async Task<Func<AccountNode, IReadOnlyList<(string AccountCode, string AccountName, decimal Amount)>>> MeasureAsync(int companyId, ReportDefinitionData data,
        IEnumerable<FormulaNode> formulas, DateOnly from, DateOnly to, ReportColumnFilter? filter, CancellationToken ct)
    {
        var withDims = filter is not null || formulas.Any(f => HasFilter(f));
        async Task<IReadOnlyList<BalanceRow>> Read(bool closing, bool dims) =>
            await balances.GetBalanceAsync(new BalanceRequest(companyId, data.Definition.ChartId, from, to, 3, closing, null, false, dims, dims), ct).ConfigureAwait(false);
        var closingRows = await Read(true, false).ConfigureAwait(false);
        var turnoverRows = await Read(false, false).ConfigureAwait(false);
        var closingDims = withDims ? await Read(true, true).ConfigureAwait(false) : [];
        var turnoverDims = withDims ? await Read(false, true).ConfigureAwait(false) : [];
        var dimensions = data.Dimensions.ToDictionary(d => (d.DimensionType, d.Code.ToUpperInvariant()), d => d.Id);
        var statementQuery = fixedAssets.FirstOrDefault();
        var usesScrap = statementQuery is not null && formulas.Any(f => UsesScrap(f));
        var scrap = usesScrap ? await statementQuery!.GetAsync(companyId, from, to, ct).ConfigureAwait(false) : [];
        // Coloanele filtrate pe centrul de cost iau casarile pe centrul liniei de casare (plan 5.1); fisele nu au proiect, deci filtrul pe proiect da 0.
        var scrapByCostCenter = usesScrap && withDims ? await statementQuery!.GetScrapByCostCenterAsync(companyId, from, to, ct).ConfigureAwait(false) : [];

        IEnumerable<BalanceRow> Filter(IEnumerable<BalanceRow> rows, string kind, string code)
        {
            var type = kind == "CC" ? "COST_CENTER" : "PROJECT";
            var id = dimensions.TryGetValue((type, code.ToUpperInvariant()), out var v) ? v : -1;
            return rows.Where(r => (kind == "CC" ? r.CostCenterId : r.ProjectId) == id);
        }

        IReadOnlyList<(string AccountCode, string AccountName, decimal Amount)> Measure(AccountNode a)
        {
            if (a.Measure == AccountMeasure.FixedAssetScrap)
            {
                string Name(string code) => closingRows.FirstOrDefault(r => r.AccountCode == code)?.AccountName ?? code;
                if (a.DimensionKind is null && filter is null)
                {
                    return [.. scrap.Where(s => s.GrossScrapped != 0 && a.Accounts.Any(x => x.Matches(s.AccountCode)))
                        .Select(s => (s.AccountCode, Name(s.AccountCode), s.GrossScrapped))];
                }

                var costCenters = new[] { (Kind: a.DimensionKind, Code: a.DimensionCode), (Kind: filter?.Kind, Code: filter?.Code) }.Where(d => d.Kind is not null).ToList();
                if (costCenters.Any(d => d.Kind != "CC"))
                {
                    return [];
                }

                var ids = costCenters.Select(d => dimensions.TryGetValue(("COST_CENTER", d.Code!.ToUpperInvariant()), out var v) ? v : -1).Distinct().ToList();
                return ids.Count != 1 ? [] : [.. scrapByCostCenter.Where(s => s.CostCenterId == ids[0] && a.Accounts.Any(x => x.Matches(s.AccountCode)))
                    .GroupBy(s => s.AccountCode).Select(g => (g.Key, Name(g.Key), g.Sum(s => s.GrossScrapped))).Where(r => r.Item3 != 0)];
            }

            var turnover = a.Measure is AccountMeasure.TurnoverDebit or AccountMeasure.TurnoverCredit;
            IEnumerable<BalanceRow> rows = a.DimensionKind is null && filter is null ? (turnover ? turnoverRows : closingRows) : (turnover ? turnoverDims : closingDims);
            if (a.DimensionKind is { } kind)
            {
                rows = Filter(rows, kind, a.DimensionCode!);
            }

            if (filter is not null)
            {
                rows = Filter(rows, filter.Kind, filter.Code);
            }

            return rows.Where(r => a.Accounts.Any(x => x.Matches(r.AccountCode))).GroupBy(r => (r.AccountCode, r.AccountName)).Select(g => (g.Key.AccountCode,
                g.Key.AccountName, a.Measure switch
                {
                    AccountMeasure.ClosingDebit => g.Sum(r => r.ClosingDebit),
                    AccountMeasure.ClosingCredit => g.Sum(r => r.ClosingCredit),
                    AccountMeasure.ClosingNet => g.Sum(r => r.ClosingDebit - r.ClosingCredit),
                    AccountMeasure.TurnoverDebit => g.Sum(r => r.PeriodDebit),
                    _ => g.Sum(r => r.PeriodCredit),
                })).ToList();
        }

        return Measure;
    }

    private static bool UsesScrap(FormulaNode node) => node switch
    {
        AccountNode a => a.Measure == AccountMeasure.FixedAssetScrap,
        FunctionNode f => f.Arguments.Any(UsesScrap),
        BinaryNode b => UsesScrap(b.Left) || UsesScrap(b.Right),
        NegateNode n => UsesScrap(n.Operand),
        _ => false,
    };

    private static bool HasFilter(FormulaNode node) => node switch
    {
        AccountNode a => a.DimensionKind is not null,
        NegateNode n => HasFilter(n.Operand),
        BinaryNode b => HasFilter(b.Left) || HasFilter(b.Right),
        FunctionNode f => f.Arguments.Any(HasFilter),
        _ => false,
    };
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportTrialBalance)]
public sealed record GetReportDefinitions : IQuery<IReadOnlyList<ReportDefinitionItemDto>>;

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportTrialBalance)]
public sealed record GetReportDefinition(int Id) : IQuery<ReportDefinitionDto>;

/// <summary>Salveaza un raport al clientului (decizia 4, drept separat); formulele se valideaza (51974), cele livrate nu se modifica (51975).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportDefine)]
[Audited("Fin.Report.Define")]
public sealed record SaveReportDefinition(int? Id, byte[]? RowVersion, string Code, string Name, int? ChartId, IReadOnlyList<ReportRowDto> Rows,
    IReadOnlyList<ReportColumnDto>? Columns = null) : ICommand<int>;

internal sealed class SaveReportDefinitionValidator : AbstractValidator<SaveReportDefinition>
{
    public SaveReportDefinitionValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Rows).NotEmpty().Must(r => r.Select(x => x.RowCode).Distinct(StringComparer.Ordinal).Count() == r.Count)
            .WithMessage("Codurile rândurilor sunt unice.");
        RuleForEach(x => x.Rows).Must(r => !string.IsNullOrWhiteSpace(r.RowCode) && r.RowCode.Length <= 30 && !string.IsNullOrWhiteSpace(r.Label))
            .WithMessage("Fiecare rând are cod și denumire.");
        RuleFor(x => x.Columns).Must(c => c is null || (c.Count <= 24 && c.Select(x => x.ColumnCode).Distinct(StringComparer.Ordinal).Count() == c.Count))
            .WithMessage("Coloanele au coduri unice, cel mult 24.");
        RuleForEach(x => x.Columns).Must(ValidColumn).WithMessage("Coloana are cod, denumire și parametrii tipului ei (luna 1–12, dimensiunea CC sau PR cu codul, firma).");
    }

    internal static bool ValidColumn(ReportColumnDto c) =>
        !string.IsNullOrWhiteSpace(c.ColumnCode) && c.ColumnCode.Length <= 30 && !string.IsNullOrWhiteSpace(c.Label) && c.Label.Length <= 100 && c.Kind switch
        {
            1 or 2 => c.MonthNumber is null && c.DimensionKind is null && c.CompanyId is null,
            3 => c.MonthNumber is >= 1 and <= 12 && c.DimensionKind is null && c.CompanyId is null,
            4 => c.DimensionKind is "CC" or "PR" && !string.IsNullOrWhiteSpace(c.DimensionCode) && c.DimensionCode.Length <= 30 && c.MonthNumber is null
                && c.CompanyId is null,
            5 => c.CompanyId is > 0 && c.MonthNumber is null && c.DimensionKind is null,
            _ => false,
        };
}

/// <summary>Ruleaza un raport definit pe o perioada (intr-un an financiar), cu perioada de comparatie optionala (anul precedent).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportTrialBalance)]
public sealed record RunReport(int DefinitionId, DateOnly From, DateOnly To, DateOnly? PreviousFrom = null, DateOnly? PreviousTo = null) : IQuery<ReportResultDto>;

/// <summary>Detalierea unei celule pana la conturile care au contribuit (C5.1b); ColumnCode null = perioada aleasa.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportTrialBalance)]
public sealed record GetReportCellAccounts(int DefinitionId, string RowCode, string? ColumnCode, DateOnly From, DateOnly To, DateOnly? PreviousFrom = null,
    DateOnly? PreviousTo = null) : IQuery<IReadOnlyList<ReportCellAccountDto>>;

/// <summary>Raportul definit descarcat (Excel, CSV, PDF) cu aceleasi coloane ca ecranul (C5.1b).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportTrialBalance)]
public sealed record ExportReport(int DefinitionId, DateOnly From, DateOnly To, ReportFormat Format, DateOnly? PreviousFrom = null, DateOnly? PreviousTo = null)
    : IQuery<ExportedFile>;

internal sealed class ExportReportValidator : AbstractValidator<ExportReport>
{
    public ExportReportValidator()
    {
        RuleFor(x => x.Format).IsInEnum();
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From);
    }
}

internal sealed class ReportDefinitionHandlers(IReportDefinitionStore store, ReportEngine engine, ICurrentContext context, IAuditScope audit, IReportExporter exporter) :
    IQueryHandler<GetReportDefinitions, IReadOnlyList<ReportDefinitionItemDto>>, IQueryHandler<GetReportDefinition, ReportDefinitionDto>,
    ICommandHandler<SaveReportDefinition, int>, IQueryHandler<RunReport, ReportResultDto>,
    IQueryHandler<GetReportCellAccounts, IReadOnlyList<ReportCellAccountDto>>, IQueryHandler<ExportReport, ExportedFile>
{
    public Task<IReadOnlyList<ReportDefinitionItemDto>> Handle(GetReportDefinitions request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, cancellationToken);

    public async Task<ReportDefinitionDto> Handle(GetReportDefinition request, CancellationToken cancellationToken) =>
        (await Load(request.Id, cancellationToken).ConfigureAwait(false)).Definition;

    public async Task<int> Handle(SaveReportDefinition request, CancellationToken cancellationToken)
    {
        ReportEngine.Validate(request.Rows, await store.AccountCodesAsync(context.CompanyId, request.ChartId, cancellationToken).ConfigureAwait(false));
        var columns = request.Columns ?? [];
        if (columns.Any(c => c.Kind == 5))
        {
            // C5.1b: coloanele pe firme doar pe firmele la care autorul are dreptul de rapoarte.
            var allowed = (await store.CompaniesAsync(context.UserId, FinancePermissions.ReportTrialBalance, cancellationToken).ConfigureAwait(false))
                .Select(c => c.Id).ToHashSet();
            if (columns.Any(c => c.Kind == 5 && !allowed.Contains(c.CompanyId!.Value)))
            {
                throw new ErpValidationException(new Dictionary<string, string[]>
                {
                    ["columns"] = ["Coloana pe o firmă la care nu aveți dreptul de rapoarte."],
                });
            }
        }

        var id = await store.SaveAsync(context.CompanyId, request.Id, request.RowVersion, request.Code.Trim(), request.Name.Trim(), request.ChartId, request.Rows,
            columns, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.ReportDefinition", id, new { request.Code, Rows = request.Rows.Count });
        return id;
    }

    public async Task<ReportResultDto> Handle(RunReport request, CancellationToken cancellationToken)
    {
        var data = await Load(request.DefinitionId, cancellationToken).ConfigureAwait(false);
        var columns = await Columns(data, request.From, request.To, request.PreviousFrom, request.PreviousTo, cancellationToken).ConfigureAwait(false);
        var values = new List<IReadOnlyDictionary<string, decimal>>(columns.Count);
        foreach (var (column, columnData, filter) in columns)
        {
            values.Add(await engine.RunAsync(column.CompanyId, columnData, column.From, column.To, filter, cancellationToken).ConfigureAwait(false));
        }

        // Current si Previous raman pentru ecranele existente: prima coloana de tip perioada aleasa si prima de comparatie.
        var d = data.Definition;
        var configured = d.Columns is { Count: > 0 };
        var currentIndex = configured ? IndexOf(d.Columns!, 1) : 0;
        var previousIndex = configured ? IndexOf(d.Columns!, 2) : (columns.Count > 1 ? 1 : -1);
        string? Value(int index, string row) => index >= 0 && values[index].TryGetValue(row, out var v) ? Money.Format(v) : null;
        return new ReportResultDto(d.Id, d.Code, d.Name, request.From, request.To, request.PreviousFrom, request.PreviousTo, d.Rows.Select(r => new ReportResultRowDto(
            r.RowCode, r.Label, r.IsTotal, r.Indent, Value(currentIndex, r.RowCode), Value(previousIndex, r.RowCode),
            values.Select(v => v.TryGetValue(r.RowCode, out var x) ? Money.Format(x) : null).ToList())).ToList(), columns.Select(c => c.Column).ToList());
    }

    public async Task<IReadOnlyList<ReportCellAccountDto>> Handle(GetReportCellAccounts request, CancellationToken cancellationToken)
    {
        var data = await Load(request.DefinitionId, cancellationToken).ConfigureAwait(false);
        if (!data.Definition.Rows.Any(r => r.RowCode == request.RowCode))
        {
            throw new ErpException(ErpErrorKind.NotFound, "FIN_REPORT_ROW_NOT_FOUND", "Rândul nu există în raport.");
        }

        var columns = await Columns(data, request.From, request.To, request.PreviousFrom, request.PreviousTo, cancellationToken).ConfigureAwait(false);
        var match = request.ColumnCode is null ? columns[0] : columns.FirstOrDefault(c => c.Column.ColumnCode == request.ColumnCode);
        if (match.Column is null)
        {
            throw new ErpException(ErpErrorKind.NotFound, "FIN_REPORT_COLUMN_NOT_FOUND", "Coloana nu există în raport.");
        }

        var (column, columnData, filter) = match;
        var accounts = await engine.ContributionsAsync(column.CompanyId, columnData, request.RowCode, column.From, column.To, filter, cancellationToken)
            .ConfigureAwait(false);
        return accounts.Select(a => new ReportCellAccountDto(a.AccountCode, a.AccountName, ReportFormula.MeasureCode(a.Measure), Money.Format(a.Amount), column.From,
            column.To, column.CompanyId)).ToList();
    }

    public async Task<ExportedFile> Handle(ExportReport request, CancellationToken cancellationToken)
    {
        var result = await Handle(new RunReport(request.DefinitionId, request.From, request.To, request.PreviousFrom, request.PreviousTo), cancellationToken)
            .ConfigureAwait(false);
        var columns = result.Columns ?? [];
        var table = new ReportTable(result.Name, result.Code.Length > 31 ? result.Code[..31] : result.Code,
            [new Erp.Core.Contracts.ReportColumn("row", "Rând"), new Erp.Core.Contracts.ReportColumn("label", "Denumire"),
                .. columns.Select(c => new Erp.Core.Contracts.ReportColumn(c.ColumnCode, c.Label, true))],
            result.Rows.Select(r => (IReadOnlyList<string?>)[r.RowCode, new string(' ', r.Indent * 2) + r.Label, .. r.Values ?? []]).ToList(),
            [$"Perioada {request.From:dd.MM.yyyy} – {request.To:dd.MM.yyyy}"]);
        return await exporter.ExportAsync(table, request.Format, $"{result.Code}_{request.From:yyyy-MM-dd}_{request.To:yyyy-MM-dd}", request.To, cancellationToken)
            .ConfigureAwait(false);
    }

    private static int IndexOf(IReadOnlyList<ReportColumnDto> columns, byte kind)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            if (columns[i].Kind == kind)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Coloanele rularii (C5.1b): cele definite, altfel perioada aleasa si (daca e ceruta) cea de comparatie. Perioada de comparatie implicita e
    /// aceeasi perioada cu un an inainte; luna e luna calendaristica a anului datei de sfarsit; firma coloanei aduce dimensiunile ei.
    /// </summary>
    private async Task<IReadOnlyList<(ReportResultColumnDto Column, ReportDefinitionData Data, ReportColumnFilter? Filter)>> Columns(ReportDefinitionData data,
        DateOnly from, DateOnly to, DateOnly? previousFrom, DateOnly? previousTo, CancellationToken ct)
    {
        var defined = data.Definition.Columns ?? [];
        var pf = previousFrom ?? from.AddYears(-1);
        var pt = previousTo ?? to.AddYears(-1);
        if (defined.Count == 0)
        {
            var list = new List<(ReportResultColumnDto, ReportDefinitionData, ReportColumnFilter?)>
            {
                (new ReportResultColumnDto("CURRENT", "Perioada", from, to, context.CompanyId, null, null), data, null),
            };
            if (previousFrom is not null && previousTo is not null)
            {
                list.Add((new ReportResultColumnDto("PREVIOUS", "Perioada de comparație", pf, pt, context.CompanyId, null, null), data, null));
            }

            return list;
        }

        IReadOnlyDictionary<int, ReportCompany>? companies = null;
        if (defined.Any(c => c.Kind == 5))
        {
            companies = (await store.CompaniesAsync(context.UserId, FinancePermissions.ReportTrialBalance, ct).ConfigureAwait(false)).ToDictionary(c => c.Id);
        }

        return defined.Select(c =>
        {
            var (f, t) = c.Kind switch
            {
                2 => (pf, pt),
                3 => (new DateOnly(to.Year, c.MonthNumber!.Value, 1), new DateOnly(to.Year, c.MonthNumber!.Value, 1).AddMonths(1).AddDays(-1)),
                _ => (from, to),
            };
            var company = context.CompanyId;
            var columnData = data;
            if (c.Kind == 5)
            {
                // Firma coloanei: doar daca utilizatorul are dreptul de rapoarte acolo; dimensiunile formulelor sunt ale ei.
                var target = companies!.TryGetValue(c.CompanyId!.Value, out var x) ? x
                    : throw new ErpException(ErpErrorKind.Forbidden, "FIN_REPORT_COMPANY_FORBIDDEN", $"Nu aveți dreptul de rapoarte pe firma coloanei {c.Label}.");
                company = target.Id;
                columnData = data with { Dimensions = target.Dimensions };
            }

            var filter = c.Kind == 4 ? new ReportColumnFilter(c.DimensionKind!, c.DimensionCode!) : null;
            return (new ReportResultColumnDto(c.ColumnCode, c.Label, f, t, company, filter?.Kind, filter?.Code), columnData, filter);
        }).ToList();
    }

    private async Task<ReportDefinitionData> Load(int id, CancellationToken ct) =>
        await store.GetAsync(context.CompanyId, id, null, null, ct).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_REPORT_NOT_FOUND", "Raportul nu există.");
}
