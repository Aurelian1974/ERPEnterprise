using System.Data;
using System.Text.Json;
using Dapper;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Erp.Core.Contracts;
using Erp.Finance.Application.Periods;
using Erp.Finance.Contracts.Periods;
using Erp.Finance.Infrastructure.Treasury;

namespace Erp.Finance.Infrastructure.Periods;

/// <summary>Lista de verificari prin fin.usp_PeriodCloseRun_*, fin.usp_AccountingPeriod_Get, fin.usp_PeriodCloseStep_Active (NET-06).</summary>
public sealed class PeriodCloseStore(IDbSession session, IEnumerable<ISubledgerBalanceProvider> subledgers) : IPeriodCloseStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<(DateOnly Start, DateOnly End, PeriodState Status)?> PeriodAsync(int companyId, int periodId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleOrDefaultAsync<(int Id, DateTime Start, DateTime End, byte Status)?>(Command("fin.usp_AccountingPeriod_Get",
            new { CompanyId = companyId, Id = periodId }, ct)).ConfigureAwait(false);
        return row is { } r ? (DateOnly.FromDateTime(r.Start), DateOnly.FromDateTime(r.End), (PeriodState)r.Status) : null;
    }

    public async Task<IReadOnlySet<string>> ActiveStepsAsync(CancellationToken ct) =>
        (await session.Connection.QueryAsync<string>(Command("fin.usp_PeriodCloseStep_Active", null, ct)).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);

    public async Task<long> SaveRunAsync(int companyId, int periodId, bool canClose, IReadOnlyList<CloseStepRecord> steps, int userId, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<long>(Command("fin.usp_PeriodCloseRun_Save", new
        {
            CompanyId = companyId, PeriodId = periodId, CanClose = canClose, UserId = userId,
            Steps = JsonSerializer.Serialize(steps.Select(s => new
            {
                stepCode = s.StepCode, severity = (byte)s.Severity, allowOverride = s.AllowOverride, outcome = (byte)s.Outcome, summary = s.Summary,
                issues = s.Issues.Count == 0 ? null : JsonSerializer.Serialize(s.Issues.Take(200), Json), overrideReason = s.OverrideReason, overriddenBy = s.OverriddenBy,
            })),
        }, ct)).ConfigureAwait(false);

    public async Task<CloseRunDto?> LatestAsync(int companyId, int periodId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fin.usp_PeriodCloseRun_Latest", new { CompanyId = companyId, PeriodId = periodId }, ct))
            .ConfigureAwait(false);
        var run = (await grid.ReadAsync<(long Id, int PeriodId, bool CanClose, DateTime StartedAt, string? StartedByName)>().ConfigureAwait(false)).ToList();
        var steps = (await grid.ReadAsync<StepRow>().ConfigureAwait(false)).Select(s => new CloseStepDto(s.StepCode, s.Name, (CloseCheckSeverity)s.Severity,
            s.AllowOverride, (CloseCheckOutcome)s.Outcome, s.Summary, s.Issues is null ? [] : JsonSerializer.Deserialize<List<CloseCheckIssue>>(s.Issues, Json) ?? [],
            s.OverrideReason, s.OverriddenByName, s.OverriddenAt)).ToList();
        return run.Count == 0 ? null : new CloseRunDto(run[0].Id, run[0].PeriodId, run[0].CanClose, run[0].StartedAt, run[0].StartedByName, steps);
    }

    public Task OverrideAsync(int companyId, long runId, string stepCode, string reason, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_PeriodCloseRunStep_Override", new
        {
            CompanyId = companyId, RunId = runId, StepCode = stepCode, Reason = reason, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<ReconciliationRowDto>> ReconciliationAsync(int companyId, DateOnly asOf, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fin.usp_Reconciliation_Get", new
        {
            CompanyId = companyId, AsOf = asOf.ToDateTime(TimeOnly.MinValue), Explain = true,
        }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<(byte Area, int KeyId, string? KeyName, decimal Ledger, decimal Subledger, decimal Difference)>().ConfigureAwait(false)).ToList();
        var explain = (await grid.ReadAsync<(byte Area, int KeyId, long QueueId, string DocumentNo, byte Reason, decimal Amount)>().ConfigureAwait(false))
            .ToLookup(e => (e.Area, e.KeyId));
        var result = rows.Select(r => new ReconciliationRowDto(r.Area, r.KeyId, r.KeyName, Domain.Money.Format(r.Ledger), Domain.Money.Format(r.Subledger),
            Domain.Money.Format(r.Difference), explain[(r.Area, r.KeyId)].Select(e => new ReconciliationExplanationDto(e.QueueId, e.DocumentNo, e.Reason,
                Domain.Money.Format(e.Amount))).ToList())).ToList();
        grid.Dispose();

        // Evidentele operative ale celorlalte module (Stocuri: zona 4, pe gestiune), fata de soldul contabil al rolurilor lor.
        foreach (var provider in subledgers)
        {
            var ledger = (await session.Connection.QueryAsync<(int KeyId, decimal Amount)>(Command("fin.usp_Reconciliation_Ledger", new
            {
                CompanyId = companyId, AsOf = asOf.ToDateTime(TimeOnly.MinValue), Roles = string.Join(',', provider.LedgerRoles),
            }, ct)).ConfigureAwait(false)).ToDictionary(l => l.KeyId, l => l.Amount);
            var balances = (await provider.GetBalancesAsync(companyId, asOf, ct).ConfigureAwait(false)).ToDictionary(b => b.KeyId);
            foreach (var key in ledger.Keys.Union(balances.Keys).Order())
            {
                var g = ledger.GetValueOrDefault(key);
                var b = balances.GetValueOrDefault(key);
                var sub = b?.Amount ?? 0;
                if (g != sub)
                {
                    result.Add(new ReconciliationRowDto(provider.Area, key, b?.KeyName, Domain.Money.Format(g), Domain.Money.Format(sub), Domain.Money.Format(g - sub),
                        []));
                }
            }
        }

        return result;
    }

    public async Task<ClosingWrite> GenerateClosingAsync(int companyId, int periodId, ClosingKind kind, bool annualOnly, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<(long? EntryId, bool IsNew, int OldVersion, decimal OldTotal)>(Command("fin.usp_ClosingEntry_Generate", new
        {
            CompanyId = companyId, PeriodId = periodId, Kind = (byte)kind, AnnualOnly = annualOnly, Preview = false, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new ClosingWrite(r.EntryId, r.IsNew, r.OldVersion, r.OldTotal);
    }

    public async Task<IReadOnlyList<ClosingLineDto>> PreviewClosingAsync(int companyId, int periodId, ClosingKind kind, bool annualOnly, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(string Code, string Name, byte Side, decimal Amount)>(Command("fin.usp_ClosingEntry_Generate", new
        {
            CompanyId = companyId, PeriodId = periodId, Kind = (byte)kind, AnnualOnly = annualOnly, Preview = true, UserId = 1,
        }, ct)).ConfigureAwait(false)).Select(l => new ClosingLineDto(l.Code, l.Name, l.Side, Domain.Money.Format(l.Amount))).ToList();

    public async Task<Application.Accounting.JournalEntryHeader> HeaderAsync(long entryId, CancellationToken ct)
    {
        var h = await session.Connection.QuerySingleAsync<(long Id, int CompanyId, string JournalCode, int Number, DateTime AccountingDate, byte SourceKind,
            string? SourceDocumentType, long? SourceDocumentId, decimal TotalDebit, byte[] RowVersion)>(Command("fin.usp_JournalEntry_Header", new { Id = entryId }, ct))
            .ConfigureAwait(false);
        return new Application.Accounting.JournalEntryHeader(h.Id, h.CompanyId, h.JournalCode, h.Number, DateOnly.FromDateTime(h.AccountingDate),
            (Contracts.Accounting.EntrySourceKind)h.SourceKind, h.SourceDocumentType, h.SourceDocumentId, h.TotalDebit, h.RowVersion);
    }

    public async Task<bool> AnnualOnlyAsync(int companyId, CancellationToken ct) =>
        string.Equals(await session.Connection.QuerySingleOrDefaultAsync<string?>(Command("fin.usp_CompanySetting_Get",
            new { CompanyId = companyId, Code = ClosingEntries.AnnualOnlySetting }, ct)).ConfigureAwait(false), "true", StringComparison.OrdinalIgnoreCase);

    private CommandDefinition Command(string name, object? parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record StepRow(string StepCode, string Name, byte Severity, bool AllowOverride, byte Outcome, string Summary, string? Issues,
        string? OverrideReason, string? OverriddenByName, DateTime? OverriddenAt);
}

/// <summary>
/// Pasii listei de verificari scrisi in SQL (fin.usp_PeriodClose_Check): fiecare intoarce problemele gasite; fara probleme, pasul e in regula.
/// Luna anterioara, evenimentele in tranzit si coada „De contat” nu permit trecerea peste ele (C3 decizia 4).
/// </summary>
public sealed class SqlPeriodCloseCheck(IDbSession session, string code, CloseCheckSeverity severity, bool allowOverride, string okSummary, string failSummary)
    : IPeriodCloseCheck
{
    public string Code => code;

    public CloseCheckSeverity Severity => severity;

    public bool AllowOverride => allowOverride;

    public async Task<CloseCheckResult> RunAsync(int companyId, DateOnly periodStart, DateOnly periodEnd, CancellationToken ct)
    {
        var issues = (await session.Connection.QueryAsync<CloseCheckIssue>(new CommandDefinition("fin.usp_PeriodClose_Check", new
        {
            CompanyId = companyId, Code = code, Start = periodStart.ToDateTime(TimeOnly.MinValue), End = periodEnd.ToDateTime(TimeOnly.MinValue),
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        return issues.Count == 0
            ? new CloseCheckResult(CloseCheckOutcome.Ok, okSummary, [])
            : new CloseCheckResult(CloseCheckOutcome.Failed, string.Format(System.Globalization.CultureInfo.InvariantCulture, failSummary, issues.Count), issues);
    }

    /// <summary>Pasii livrati de C1, C2, C3 si F1, cu gravitatea si trecerea lor (C3 3.3).</summary>
    public static IEnumerable<(string Code, CloseCheckSeverity Severity, bool AllowOverride, string Ok, string Fail)> Shipped { get; } =
    [
        ("PREV_PERIOD", CloseCheckSeverity.Blocking, false, "Luna anterioară e închisă.", "Luna anterioară nu e închisă."),
        ("EVENTS_IN_TRANSIT", CloseCheckSeverity.Blocking, false, "Toate documentele validate au ajuns la contare.", "{0} documente validate nu au ajuns încă la contare."),
        ("CASH_DAYS", CloseCheckSeverity.Blocking, true, "Toate zilele de casă sunt închise.", "{0} zile de casă deschise."),
        ("BANK_STATEMENTS", CloseCheckSeverity.Blocking, true, "Extrasele bancare acoperă luna și liniile lor sunt validate.", "{0} probleme la extrasele bancare."),
        ("POSTING_QUEUE", CloseCheckSeverity.Blocking, false, "Coada „De contat” e goală pentru lună.", "{0} documente așteaptă în coada „De contat”."),
        ("DRAFT_ENTRIES", CloseCheckSeverity.Blocking, true, "Nicio ciornă de notă în lună.", "{0} ciorne de note în lună."),
        ("FX_REVALUATION", CloseCheckSeverity.Blocking, true, "Reevaluarea valutară a lunii e validată sau nu e necesară.", "Reevaluarea valutară a lunii nu e validată."),
        ("PROFIT_TAX", CloseCheckSeverity.Blocking, true, "Impozitul pe profit al anului e contat sau nu e luna de închidere a anului.",
            "Impozitul pe profit al anului nu e contat."),
        ("ALT_MAPPING", CloseCheckSeverity.Blocking, false, "Planurile cu mapare completă nu au linii nemapate.", "{0} planuri alternative au linii nemapate."),
        ("ABNORMAL_BALANCES", CloseCheckSeverity.Warning, false, "Niciun sold pe partea greșită.", "{0} conturi cu sold pe partea greșită."),
    ];
}

/// <summary>
/// Pasul RECONCILIATION (C3 3.4): concordantele din SQL (clienti, furnizori, casa, banci, avansuri 542, TVA neexigibila) si evidentele operative ale modulelor (ISubledgerBalanceProvider,
/// de exemplu stocul pe gestiune); blocant, cu trecere permisa.
/// </summary>
public sealed class ReconciliationCheck(IPeriodCloseStore store, IEnumerable<ISubledgerBalanceProvider> subledgers) : IPeriodCloseCheck
{
    public string Code => "RECONCILIATION";

    public CloseCheckSeverity Severity => CloseCheckSeverity.Blocking;

    public bool AllowOverride => true;

    public async Task<CloseCheckResult> RunAsync(int companyId, DateOnly periodStart, DateOnly periodEnd, CancellationToken ct)
    {
        var areas = subledgers.ToDictionary(s => s.Area, s => s.AreaName);
        var explained = new Dictionary<byte, IReadOnlyDictionary<int, decimal>>();
        foreach (var provider in subledgers)
        {
            explained[provider.Area] = await provider.GetExplainedDifferencesAsync(companyId, periodEnd, ct).ConfigureAwait(false);
        }

        // Diferentele explicate in modulul evidentei (de exemplu concordanta Stocurilor, S7 3.3) nu mai blocheaza, cat timp sunt exact cele explicate.
        var rows = (await store.ReconciliationAsync(companyId, periodEnd, ct).ConfigureAwait(false))
            .Where(r => !(explained.TryGetValue(r.Area, out var keys) && keys.TryGetValue(r.KeyId, out var amount)
                && amount == decimal.Parse(r.Difference, System.Globalization.CultureInfo.InvariantCulture)))
            .ToList();
        var issues = rows.Select(r => new CloseCheckIssue(
            $"{(r.Area switch { 1 => "Clienți", 2 => "Furnizori", 3 => "Casa", 6 => "Bănci", 7 => "Avansuri spre decontare", 8 => "TVA neexigibilă", _ => areas.GetValueOrDefault(r.Area, "Evidență") })} · {r.KeyName ?? "—"}: contabil {r.Ledger}, evidență {r.Subledger}",
            r.KeyId.ToString(System.Globalization.CultureInfo.InvariantCulture), decimal.Parse(r.Difference, System.Globalization.CultureInfo.InvariantCulture))).ToList();
        return issues.Count == 0
            ? new CloseCheckResult(CloseCheckOutcome.Ok, "Concordanțele nu au diferențe.", [])
            : new CloseCheckResult(CloseCheckOutcome.Failed, $"{issues.Count} diferențe de concordanță.", issues);
    }
}

/// <summary>Definitiile pasilor si confirmarile pasilor proprii prin fin.usp_PeriodCloseStep_*, setarile prin fin.usp_CompanySetting_* (NET-06).</summary>
public sealed class CloseChecklistStore(IDbSession session) : ICloseChecklistStore
{
    public async Task<IReadOnlyList<CloseStepDefinitionRecord>> ListAsync(CancellationToken ct) =>
        (await session.Connection.QueryAsync<CloseStepDefinitionRecord>(Command("fin.usp_PeriodCloseStep_List", null, ct)).ConfigureAwait(false)).ToList();

    public Task SaveAsync(string code, string name, string? description, int sortOrder, bool isActive, byte[]? rowVersion, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_PeriodCloseStep_Save", new
        {
            Code = code, Name = name, Description = description, SortOrder = sortOrder, IsActive = isActive, RowVersion = rowVersion, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<ManualStepRecord>> ManualAsync(int companyId, int periodId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ManualStepRecord>(Command("fin.usp_PeriodCloseStep_Manual", new { CompanyId = companyId, PeriodId = periodId }, ct))
            .ConfigureAwait(false)).ToList();

    public Task ConfirmAsync(int companyId, int periodId, string stepCode, bool confirm, string? note, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_PeriodCloseStep_Confirm", new
        {
            CompanyId = companyId, PeriodId = periodId, StepCode = stepCode, Confirm = confirm, Note = note, UserId = userId,
        }, ct));

    public Task<string?> SettingAsync(int companyId, string code, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<string?>(Command("fin.usp_CompanySetting_Get", new { CompanyId = companyId, Code = code }, ct));

    public Task SaveSettingAsync(int companyId, string code, string value, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_CompanySetting_Save", new { CompanyId = companyId, Code = code, Value = value, UserId = userId }, ct));

    private CommandDefinition Command(string name, object? parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}

/// <summary>
/// Inchiderea operativa automata (C3 3.2, decizia 2): zilnic la 00:40, ora Romaniei, pe fiecare firma cu ziua setata, lunile deschise scadente
/// (din ziua setata a lunii urmatoare) trec in Inchisa operativ prin comanda SoftClosePeriod, in contextul de sistem al firmei. Eroarea unei
/// luni se jurnalizeaza si nu le opreste pe celelalte.
/// </summary>
public sealed class AutoSoftCloseJob(IServiceScopeFactory scopes, FinanceConnection connection, TimeProvider time, ILogger<AutoSoftCloseJob> log)
{
    public const string JobId = "fin-period-auto-soft-close";

    /// <summary>Zilnic la 00:40, ora Romaniei.</summary>
    public const string Schedule = "40 0 * * *";

    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");

    public Task<int> RunAsync(CancellationToken ct) => RunAsync(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime), ct);

    public async Task<int> RunAsync(DateOnly today, CancellationToken ct)
    {
        List<(int CompanyId, string Value, int PeriodId, DateTime EndDate, byte[] RowVersion)> candidates;
        await using (var sql = new SqlConnection(connection.ConnectionString))
        {
            candidates = (await sql.QueryAsync<(int, string, int, DateTime, byte[])>(new CommandDefinition("""
                SELECT s.CompanyId, s.Value, p.Id, p.EndDate, p.RowVersion
                FROM fin.CompanySetting AS s
                JOIN fin.AccountingPeriod AS p ON p.CompanyId = s.CompanyId AND p.Status = 1 AND p.EndDate < @Today
                WHERE s.Code = @Code
                ORDER BY s.CompanyId, p.StartDate
                """, new { Code = AutoSoftClose.Setting, Today = today.ToDateTime(TimeOnly.MinValue) }, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }

        var closed = 0;
        foreach (var c in candidates)
        {
            if (AutoSoftClose.ParseDay(c.Value) is not { } day || !AutoSoftClose.IsDue(today, day, DateOnly.FromDateTime(c.EndDate)))
            {
                continue;
            }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(c.CompanyId);
                await scope.ServiceProvider.GetRequiredService<ISender>().Send(new SoftClosePeriod(c.PeriodId, c.RowVersion), ct).ConfigureAwait(false);
                closed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Închiderea operativă automată a lunii {PeriodId} a eșuat pentru firma {CompanyId}.", c.PeriodId, c.CompanyId);
            }
        }

        log.LogInformation("Luni închise operativ automat: {Count}.", closed);
        return closed;
    }
}
