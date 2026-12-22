using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Erp.Core.Contracts;
using Erp.Finance.Application.Periods;
using Erp.Finance.Contracts.Reporting;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Reporting;
using FluentValidation;

namespace Erp.Finance.Application.Reporting;

public sealed record StatementLineDto(string FormCode, string RowCode, string Label, bool IsTotal, string? CurrentYear, string? PriorYear);

/// <summary>O corelatie oficiala verificata la calcul (C5.2b): cele doua parti si rezultatul.</summary>
public sealed record StatementCheckDto(string Code, string Description, string LeftValue, string RightValue, bool Passed);

/// <summary>O valoare F30 completata manual (date informative fara sursa contabila), pe elementul formularului, cu motiv.</summary>
public sealed record StatementManualValueDto(string ElementCode, string Amount, string Reason);

/// <summary>
/// Situatiile financiare ale unui an (macheta c5-04): tipul (1 anuale, 2 semestriale), categoria entitatii (1 micro, 2 mica, 3 mijlocie,
/// 4 mare) si daca e confirmata, varianta formularelor (BL S1002, BS S1003, UU S1005; null pe definitiile dinainte de 2025), starea, echilibrul
/// bilantului, corelatiile nerespectate, recipisa, liniile formularelor cu anul curent si cel precedent, corelatiile si valorile manuale.
/// </summary>
public sealed record FinancialStatementDto(int Id, int Year, byte Kind, byte EntityCategory, bool CategoryConfirmed, string? Variant, int FailedChecks, byte Status,
    bool IsBalanced, DateTime CalculatedAt, DateTime? GeneratedAt, DateTime? SubmittedAt, string? RegistrationNumber, string? FileName, byte[] RowVersion,
    IReadOnlyList<StatementLineDto> Lines, IReadOnlyList<StatementCheckDto> Checks, IReadOnlyList<StatementManualValueDto> ManualValues);

public sealed record StatementLine(string FormCode, string RowCode, string Label, int SortOrder, bool IsTotal, decimal? CurrentYear, decimal? PriorYear);

public sealed record StatementCheck(string Code, string Description, decimal LeftValue, decimal RightValue, bool Passed);

public sealed record StatementCorrelation(string Code, string Description, string Expression);

/// <summary>Situatiile financiare prin fin.usp_FinancialStatement_*, fin.usp_StatementCorrelation_List (NET-06).</summary>
public interface IFinancialStatementStore
{
    Task<int> SaveAsync(int companyId, int year, byte kind, byte category, string? variant, bool isBalanced, IReadOnlyList<StatementLine> lines,
        IReadOnlyList<StatementCheck> checks, int userId, CancellationToken ct);

    Task<FinancialStatementDto?> GetAsync(int companyId, int year, byte kind, CancellationToken ct);

    Task<byte[]> TransitionAsync(int companyId, int year, byte kind, byte[] rowVersion, string action, string? fileName, byte[]? content, string? registrationNumber,
        int userId, CancellationToken ct);

    Task<(string FileName, byte[] Content)?> GetFileAsync(int companyId, int year, byte kind, CancellationToken ct);

    Task<byte[]> ConfirmCategoryAsync(int companyId, int year, byte kind, byte category, byte[] rowVersion, int userId, CancellationToken ct);

    Task<byte[]> SetManualValueAsync(int companyId, int year, byte kind, string elementCode, decimal? amount, string? reason, int userId, CancellationToken ct);

    Task<IReadOnlyList<StatementCorrelation>> CorrelationsAsync(string variant, DateOnly onDate, CancellationToken ct);
}

/// <summary>Fisierul situatiilor (C5.2b): XML-ul structurii ANAF a variantei (implementat in Infrastructure, cu datele firmei).</summary>
public interface IFinancialStatementFileGenerator
{
    Task<(string FileName, byte[] Content)> GenerateAsync(int companyId, FinancialStatementDto statement, CancellationToken ct);
}

/// <summary>
/// Categoria entitatii (C5 3.6) propusa din criteriile OMFP 1802/2014 pe anul curent (totalul activelor si cifra de afaceri, in lei; numarul
/// mediu de salariati vine cu HR): micro pana la 1,5 milioane / 3 milioane, mica pana la 20 / 40 de milioane, mijlocie pana la 86 / 172 de
/// milioane (doua criterii din trei; aici cele doua disponibile).
/// </summary>
public static class EntityCategories
{
    public static byte Propose(decimal totalAssets, decimal turnover) =>
        totalAssets <= 1_500_000m && turnover <= 3_000_000m ? (byte)1
        : totalAssets <= 20_000_000m && turnover <= 40_000_000m ? (byte)2
        : totalAssets <= 86_000_000m && turnover <= 172_000_000m ? (byte)3
        : (byte)4;
}

/// <summary>
/// Formularele pe categoria entitatii (OMF 2036/2025, C5.2b): microentitatile depun S1005 (bilant prescurtat F10S, contul prescurtat F20M),
/// entitatile mici S1003 (F10S, F20), cele mijlocii si mari S1002 (F10, F20); F40 la situatiile anuale, F30 din valorile manuale.
/// </summary>
public static class StatementForms
{
    public static string Variant(byte category) => category switch { 1 => "UU", 2 => "BS", _ => "BL" };

    /// <summary>Definitiile (codul definitiei livrate si formularul in care intra liniile) ale variantei.</summary>
    public static IReadOnlyList<(string Definition, string Form)> Of(string variant, byte kind)
    {
        var forms = new List<(string, string)>
        {
            (variant == "BL" ? "F10" : "F10S", "F10"),
            (variant == "UU" ? "F20M" : "F20", "F20"),
        };
        if (kind == 1)
        {
            forms.Add(("F40", "F40"));
        }

        return forms;
    }

    /// <summary>Elementele F30 completate automat din rezultat (unitati cu profit / pierdere / fara rezultat), deci nu manual.</summary>
    public static readonly IReadOnlySet<string> AutomaticF30 = new HashSet<string>(StringComparer.Ordinal)
    {
        "F30_0011", "F30_0012", "F30_0021", "F30_0022", "F30_0031", "F30_0032",
    };
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportStatements)]
public sealed record GetFinancialStatements(int Year, byte Kind = 1) : IQuery<FinancialStatementDto?>;

/// <summary>
/// Calculeaza situatiile (C5 4.2): formularele categoriei (confirmate sau propuse) din definitiile livrate in vigoare, pe anul curent si pe cel
/// precedent, in lei; corelatiile oficiale ale variantei; ciorna oricand.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportStatements)]
[Audited("Fin.Statements.Calculate")]
public sealed record CalculateFinancialStatements(int Year, byte Kind = 1) : ICommand<int>;

/// <summary>Confirma categoria entitatii (C5 3.6, C5.2b) si recalculeaza formularele pe ea.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportStatements)]
[Audited("Fin.Statements.ConfirmCategory")]
public sealed record ConfirmEntityCategory(int Year, byte Kind, byte Category, byte[] RowVersion) : ICommand<int>;

internal sealed class ConfirmEntityCategoryValidator : AbstractValidator<ConfirmEntityCategory>
{
    public ConfirmEntityCategoryValidator()
    {
        RuleFor(x => x.Category).InclusiveBetween((byte)1, (byte)4);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

/// <summary>
/// Valoarea manuala a unui element F30 (decizia 2: doar datele informative fara sursa contabila), cu motiv; fara suma, valoarea se sterge.
/// Elementele de rezultat (F30_0011…0032) se completeaza automat.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportStatements)]
[Audited("Fin.Statements.ManualValue")]
public sealed record SetStatementManualValue(int Year, byte Kind, string ElementCode, string? Amount, string? Reason) : ICommand<bool>;

internal sealed partial class SetStatementManualValueValidator : AbstractValidator<SetStatementManualValue>
{
    public SetStatementManualValueValidator()
    {
        RuleFor(x => x.ElementCode).NotEmpty().Must(e => e is not null && Element().IsMatch(e) && !StatementForms.AutomaticF30.Contains(e))
            .WithMessage("Elementul trebuie să fie din F30 (F30_RRRC), altul decât rezultatul completat automat.");
        RuleFor(x => x.Amount).Must(a => a is null || Money.ParseOptional(a) is not null).WithMessage("Suma nu e validă.");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).When(x => x.Amount is not null);
    }

    [GeneratedRegex("^F30_[0-9]{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex Element();
}

/// <summary>
/// Genereaza fisierul (decizia 5): doar pe anul inchis (51976), cu bilantul echilibrat (51977), categoria confirmata (51982) si fara corelatii
/// nerespectate (51983); XML-ul structurii ANAF pe formularele din 2025, JSON pe definitiile anterioare.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportStatements)]
[Audited("Fin.Statements.Generate")]
public sealed record GenerateFinancialStatements(int Year, byte Kind, byte[] RowVersion) : ICommand<byte[]>;

/// <summary>Inregistreaza depunerea cu numarul din recipisa; publica SituatiiFinanciareDepuse (C3 propune blocarea anului).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportStatementsSubmit)]
[Audited("Fin.Statements.Submit")]
public sealed record SubmitFinancialStatements(int Year, byte Kind, byte[] RowVersion, string RegistrationNumber) : ICommand<byte[]>;

internal sealed class SubmitFinancialStatementsValidator : AbstractValidator<SubmitFinancialStatements>
{
    public SubmitFinancialStatementsValidator() => RuleFor(x => x.RegistrationNumber).NotEmpty().MaximumLength(50);
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ReportStatements)]
public sealed record DownloadFinancialStatements(int Year, byte Kind) : IQuery<Settlement.DownloadedFile>;

internal sealed class FinancialStatementHandlers(IFinancialStatementStore store, IReportDefinitionStore definitions, ReportEngine engine,
    IAccountingPeriodStore periods, IFinancialStatementFileGenerator files, IOutbox outbox, IPrecisionService precision, ICurrentContext context,
    IAuditScope audit) :
    IQueryHandler<GetFinancialStatements, FinancialStatementDto?>, ICommandHandler<CalculateFinancialStatements, int>,
    ICommandHandler<ConfirmEntityCategory, int>, ICommandHandler<SetStatementManualValue, bool>,
    ICommandHandler<GenerateFinancialStatements, byte[]>, ICommandHandler<SubmitFinancialStatements, byte[]>,
    IQueryHandler<DownloadFinancialStatements, Settlement.DownloadedFile>
{
    public Task<FinancialStatementDto?> Handle(GetFinancialStatements request, CancellationToken cancellationToken) =>
        store.GetAsync(context.CompanyId, request.Year, request.Kind, cancellationToken);

    public Task<int> Handle(CalculateFinancialStatements request, CancellationToken cancellationToken) =>
        CalculateAsync(request.Year, request.Kind, cancellationToken);

    public async Task<int> Handle(ConfirmEntityCategory request, CancellationToken cancellationToken)
    {
        await store.ConfirmCategoryAsync(context.CompanyId, request.Year, request.Kind, request.Category, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        var id = await CalculateAsync(request.Year, request.Kind, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.FinancialStatement", id, new { request.Year, request.Kind, request.Category });
        return id;
    }

    public async Task<bool> Handle(SetStatementManualValue request, CancellationToken cancellationToken)
    {
        var amount = request.Amount is null ? (decimal?)null : Money.ParseOptional(request.Amount);
        await store.SetManualValueAsync(context.CompanyId, request.Year, request.Kind, request.ElementCode, amount, request.Reason?.Trim(), context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.FinancialStatement", request.Year, new { request.Kind, request.ElementCode, request.Amount, request.Reason });
        return true;
    }

    public async Task<byte[]> Handle(GenerateFinancialStatements request, CancellationToken cancellationToken)
    {
        var s = await store.GetAsync(context.CompanyId, request.Year, request.Kind, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_REPORT_NOT_FOUND", "Situațiile financiare nu sunt calculate.");
        var (fileName, content) = s.Variant is null ? LegacyFile(s) : await files.GenerateAsync(context.CompanyId, s, cancellationToken).ConfigureAwait(false);
        var version = await store.TransitionAsync(context.CompanyId, request.Year, request.Kind, request.RowVersion, "Generate", fileName, content, null, context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.FinancialStatement", s.Id, new { request.Year, request.Kind, fileName });
        return version;
    }

    public async Task<byte[]> Handle(SubmitFinancialStatements request, CancellationToken cancellationToken)
    {
        var version = await store.TransitionAsync(context.CompanyId, request.Year, request.Kind, request.RowVersion, "Submit", null, null,
            request.RegistrationNumber.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new SituatiiFinanciareDepuse(request.Year, request.Kind, request.RegistrationNumber.Trim()) { CompanyId = context.CompanyId },
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.FinancialStatement", request.Year, new { request.Kind, request.RegistrationNumber });
        return version;
    }

    public async Task<Settlement.DownloadedFile> Handle(DownloadFinancialStatements request, CancellationToken cancellationToken)
    {
        var f = await store.GetFileAsync(context.CompanyId, request.Year, request.Kind, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_REPORT_NOT_FOUND", "Fișierul nu a fost generat.");
        var type = f.FileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? "application/xml" : "application/json";
        return new Settlement.DownloadedFile(f.FileName, type, f.Content);
    }

    private async Task<int> CalculateAsync(int yearNumber, byte kind, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var years = await periods.ListAsync(context.CompanyId, ct).ConfigureAwait(false);
        var year = years.SingleOrDefault(y => y.Year == yearNumber)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_PERIOD_NOT_FOUND", "Anul financiar nu există.");
        var to = kind == 2 ? year.StartDate.AddMonths(6).AddDays(-1) : year.EndDate;
        var prior = years.SingleOrDefault(y => y.Year == yearNumber - 1);
        var priorTo = prior is null ? (DateOnly?)null : kind == 2 ? prior.StartDate.AddMonths(6).AddDays(-1) : prior.EndDate;
        var cache = new Dictionary<string, ReportDefinitionData>(StringComparer.Ordinal);

        async Task<ReportDefinitionData?> Definition(string code)
        {
            if (!cache.TryGetValue(code, out var data))
            {
                data = await definitions.GetAsync(context.CompanyId, null, code, to, ct).ConfigureAwait(false);
                if (data is not null)
                {
                    cache[code] = data;
                }
            }

            return data;
        }

        async Task<IReadOnlyDictionary<string, decimal>> Run(ReportDefinitionData data, DateOnly from, DateOnly until)
        {
            var values = await engine.RunAsync(context.CompanyId, data, from, until, amounts, ct).ConfigureAwait(false);
            return StatementMath.ToLei(ReportEngine.Formulas(data), values, amounts);
        }

        // Propunerea categoriei din bilantul si contul de profit si pierdere complete (aceleasi conturi in toate variantele).
        var balanceSheet = await Definition("F10").ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_REPORT_NOT_FOUND", "Formularul F10 nu e livrat.");
        var profitAndLoss = await Definition("F20").ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_REPORT_NOT_FOUND", "Formularul F20 nu e livrat.");
        var legacy = balanceSheet.Definition.Rows.All(r => r.RowCode != "F10.C1");
        var b = await Run(balanceSheet, year.StartDate, to).ConfigureAwait(false);
        var p = await Run(profitAndLoss, year.StartDate, to).ConfigureAwait(false);
        var proposed = EntityCategories.Propose(b.GetValueOrDefault(legacy ? "F10.90" : "F10.C1"), p.GetValueOrDefault("F20.01"));
        var existing = await store.GetAsync(context.CompanyId, yearNumber, kind, ct).ConfigureAwait(false);
        var category = existing is { CategoryConfirmed: true } ? existing.EntityCategory : proposed;
        var variant = legacy ? null : StatementForms.Variant(category);
        IReadOnlyList<(string Definition, string Form)> forms = variant is null ? [("F10", "F10"), ("F20", "F20")] : StatementForms.Of(variant, kind);

        var lines = new List<StatementLine>();
        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var (code, form) in forms)
        {
            var data = await Definition(code).ConfigureAwait(false)
                ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_REPORT_NOT_FOUND", $"Formularul {code} nu e livrat pentru {yearNumber}.");
            var current = await Run(data, year.StartDate, to).ConfigureAwait(false);
            var previous = prior is null ? null : await Run(data, prior.StartDate, priorTo!.Value).ConfigureAwait(false);
            var order = 0;
            foreach (var r in data.Definition.Rows)
            {
                decimal? c = current.TryGetValue(r.RowCode, out var cv) ? cv : null;
                decimal? pr = previous is not null && previous.TryGetValue(r.RowCode, out var pv) ? pv : null;
                lines.Add(new StatementLine(form, r.RowCode, r.Label, ++order, r.IsTotal, c, pr));
                values[r.RowCode] = c ?? 0;
            }
        }

        var balanced = legacy
            ? values.GetValueOrDefault("F10.90") == values.GetValueOrDefault("F10.91")
            : values.GetValueOrDefault("F10.C1") == values.GetValueOrDefault("F10.C2");
        var checks = new List<StatementCheck>();
        if (variant is not null)
        {
            foreach (var rule in await store.CorrelationsAsync(variant, to, ct).ConfigureAwait(false))
            {
                if (StatementMath.Check(rule.Expression, values, amounts) is { } result)
                {
                    checks.Add(new StatementCheck(rule.Code, rule.Description, result.Left, result.Right, result.Passed));
                }
            }
        }

        var id = await store.SaveAsync(context.CompanyId, yearNumber, kind, category, variant, balanced, lines, checks, context.UserId, ct).ConfigureAwait(false);
        audit.Describe("Fin.FinancialStatement", id, new
        {
            Year = yearNumber, Kind = kind, Balanced = balanced, Category = category, Variant = variant, Failed = checks.Count(c => !c.Passed),
        });
        return id;
    }

    /// <summary>Fisierul situatiilor calculate pe definitiile dinainte de 2025 (fara structura ANAF curenta): JSON-ul liniilor.</summary>
    private static readonly JsonSerializerOptions LegacyJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static (string FileName, byte[] Content) LegacyFile(FinancialStatementDto s)
    {
        var content = JsonSerializer.SerializeToUtf8Bytes(new
        {
            s.Year, s.Kind, s.EntityCategory,
            Forms = s.Lines.GroupBy(l => l.FormCode).Select(g => new { Form = g.Key, Rows = g.Select(l => new { l.RowCode, l.CurrentYear, l.PriorYear }) }),
        }, LegacyJson);
        return (string.Create(CultureInfo.InvariantCulture, $"SF_{s.Year}_{s.Kind}.json"), content);
    }
}
