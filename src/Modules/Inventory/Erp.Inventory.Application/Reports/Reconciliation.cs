using System.Text.Json;
using System.Text.Json.Serialization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Reports;

/// <summary>O gestiune a concordantei stoc–contabilitate (macheta s7-02): diferenta = contabilitate − stoc, cauzele si explicatia.</summary>
public sealed record StockReconciliationLineDto(long Id, int WarehouseId, string WarehouseCode, string WarehouseName, string? Accounts, string StockValue,
    string LedgerValue, string Difference, IReadOnlyList<string> Causes, bool IsExplained, string? ExplanationReason, string? ExplanationDocument,
    string? ExplainedByName, DateTime? ExplainedAt, byte[] RowVersion)
{
    [JsonIgnore]
    public int WarehouseDimensionId { get; init; }
}

/// <summary>Ultima rulare a concordantei (la o data sau in general): tipul (1 zilnic, 2 inchiderea lunii, 3 la cerere), totalurile si gestiunile.</summary>
public sealed record StockReconciliationDto(int Id, DateOnly AtDate, byte RunKind, bool IsBalanced, string StockTotal, string LedgerTotal, DateTime CreatedAt,
    IReadOnlyList<StockReconciliationLineDto> Lines);

public sealed record StockReconciliationRunHead(int Id, DateTime AtDate, byte RunKind, bool IsBalanced, decimal StockTotal, decimal LedgerTotal, DateTime CreatedAt);

public sealed record StockReconciliationLineRow(long Id, int WarehouseId, string WarehouseCode, string WarehouseName, int WarehouseDimensionId, string? Accounts,
    decimal StockValue, decimal LedgerValue, decimal Difference, string? Causes, bool IsExplained, string? ExplanationReason, string? ExplanationDocument,
    string? ExplainedByName, DateTime? ExplainedAt, byte[] RowVersion);

/// <summary>O linie de salvat: gestiunea, conturile, valorile si cauzele (JSON).</summary>
public sealed record StockReconciliationLineInput(int WarehouseId, string? Accounts, decimal StockValue, decimal LedgerValue, string? Causes);

/// <summary>Evenimentele de stoc din outbox inca netransmise contabilitatii, pe gestiune.</summary>
public sealed record PendingStockEvents(int WarehouseId, int Events, decimal Amount);

/// <summary>
/// Accesul la date al concordantei (inv.usp_Reconciliation_*, inv.usp_ReconciliationLine_Explain, inv.usp_StockSubledger_Balance).
/// </summary>
public interface IStockReconciliationStore
{
    Task<IReadOnlyList<SubledgerBalance>> StockBalancesAsync(int companyId, DateOnly atDate, CancellationToken ct);

    Task<IReadOnlyList<PendingStockEvents>> PendingEventsAsync(int companyId, CancellationToken ct);

    Task<int> SaveAsync(int companyId, DateOnly atDate, byte runKind, IReadOnlyList<StockReconciliationLineInput> lines, int userId, CancellationToken ct);

    Task<(StockReconciliationRunHead? Head, IReadOnlyList<StockReconciliationLineRow> Lines)> GetAsync(int companyId, DateOnly? atDate, int? runId,
        CancellationToken ct);

    Task<int> ExplainAsync(int companyId, long lineId, string reason, string? document, byte[] rowVersion, int userId, CancellationToken ct);

    Task<IReadOnlyDictionary<int, decimal>> ExplainedAsync(int companyId, DateOnly asOf, CancellationToken ct);
}

/// <summary>
/// Concordanta stoc–contabilitate (02.05, S7 3.3): pe gestiune, valoarea stocului (inv.usp_StockSubledger_Balance) fata de soldul contabil al rolurilor
/// de stoc (Finante, prin ISubledgerLedgerQuery), cu cauzele: note fara document de stoc, evenimente necontate, evenimente netransmise.
/// </summary>
public sealed class StockReconciliationService(IStockReconciliationStore store, ISubledgerLedgerQuery ledger, IOutbox outbox)
{
    public static readonly IReadOnlyList<string> LedgerRoles = ["StockAccount", "RetailMarkup", "VatPending"];

    private static readonly IReadOnlyList<string> StockEvents = ["MiscareStocValidata", "CostStocAjustat"];

    private const int MaxCauses = 20;

    internal static string Money(decimal value) => Math.Round(value, 2).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<int> RunAsync(int companyId, DateOnly atDate, byte runKind, int userId, CancellationToken ct)
    {
        var stock = (await store.StockBalancesAsync(companyId, atDate, ct).ConfigureAwait(false)).ToDictionary(b => b.KeyId, b => b.Amount);
        var accounts = (await ledger.GetBalancesAsync(companyId, atDate, LedgerRoles, ct).ConfigureAwait(false)).ToLookup(b => b.KeyId);
        var keys = stock.Keys.Union(accounts.Select(g => g.Key)).Where(k => k != 0).Order().ToList();
        var values = keys.Select(k => (Key: k, Stock: stock.GetValueOrDefault(k), Ledger: accounts[k].Sum(a => a.Amount),
            Accounts: string.Join(", ", accounts[k].Where(a => a.Amount != 0).Select(a => a.AccountCode).Distinct().Order(StringComparer.Ordinal)))).ToList();

        ILookup<int, LedgerCause> causes = Array.Empty<LedgerCause>().ToLookup(c => c.KeyId);
        IReadOnlyDictionary<int, PendingStockEvents> pending = new Dictionary<int, PendingStockEvents>();
        if (values.Any(v => v.Stock != v.Ledger))
        {
            causes = (await ledger.GetCausesAsync(companyId, atDate, LedgerRoles, StockEvents, ct).ConfigureAwait(false)).ToLookup(c => c.KeyId);
            pending = (await store.PendingEventsAsync(companyId, ct).ConfigureAwait(false)).ToDictionary(p => p.WarehouseId);
        }

        var lines = values.Select(v =>
        {
            List<string>? texts = null;
            if (v.Stock != v.Ledger)
            {
                texts = [.. causes[v.Key].Take(MaxCauses).Select(c => c.Kind == 1
                    ? $"Notă contabilă fără document de stoc: {c.DocumentRef} din {c.AccountingDate:dd.MM.yyyy}, cont {c.AccountCode}, {Money(c.Amount)}"
                    : $"Eveniment necontat încă: {c.DocumentRef} din {c.AccountingDate:dd.MM.yyyy}, {Money(c.Amount)}")];
                if (pending.TryGetValue(v.Key, out var p))
                {
                    texts.Add($"{p.Events} evenimente de stoc netransmise contabilității, {Money(p.Amount)}");
                }
            }

            return new StockReconciliationLineInput(v.Key, v.Accounts.Length == 0 ? null : v.Accounts, v.Stock, v.Ledger,
                texts is { Count: > 0 } ? JsonSerializer.Serialize(texts) : null);
        }).ToList();

        var runId = await store.SaveAsync(companyId, atDate, runKind, lines, userId, ct).ConfigureAwait(false);
        var explained = await store.ExplainedAsync(companyId, atDate, ct).ConfigureAwait(false);
        var differences = lines.Where(l => l.StockValue != l.LedgerValue).Select(l => new ConcordantaStocLinie(l.WarehouseId, l.Accounts, l.StockValue,
            l.LedgerValue, l.LedgerValue - l.StockValue, l.Causes is null ? [] : JsonSerializer.Deserialize<List<string>>(l.Causes) ?? [],
            explained.TryGetValue(l.WarehouseId, out var d) && d == l.LedgerValue - l.StockValue)).ToList();
        var evt = new ConcordantaStocCalculata(atDate, runKind, differences.Count == 0, differences) { CompanyId = companyId };
        await outbox.EnqueueAsync(evt, ct).ConfigureAwait(false);
        return runId;
    }
}

/// <summary>Rularea concordantei la cerere (RunKind 3), la data data sau azi (S7 3.3).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReconciliationExplain)]
[Audited("Inv.Reconciliation.Run")]
public sealed record RunStockReconciliation(DateOnly? AtDate = null, byte RunKind = 3) : ICommand<StockReconciliationDto>;

/// <summary>Explicarea diferentei unei gestiuni (motiv, document); C3 nu o mai blocheaza cat timp diferenta ramane aceeasi (S7 3.3).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReconciliationExplain)]
[Audited("Inv.Reconciliation.Explain")]
public sealed record ExplainReconciliationDifference(long LineId, string Reason, string? Document, byte[] RowVersion) : ICommand<StockReconciliationDto>;

/// <summary>Ultima concordanta (la data data sau cea mai recenta); gestiunile filtrate pe drepturile de valoare ale utilizatorului.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReportViewValue)]
public sealed record GetStockReconciliation(DateOnly? AtDate = null) : IQuery<StockReconciliationDto?>;

internal sealed class RunStockReconciliationValidator : AbstractValidator<RunStockReconciliation>
{
    public RunStockReconciliationValidator() =>
        RuleFor(x => x.RunKind).InclusiveBetween((byte)1, (byte)3).WithMessage("Rularea este zilnică, la închiderea lunii sau la cerere.");
}

internal sealed class ExplainReconciliationDifferenceValidator : AbstractValidator<ExplainReconciliationDifference>
{
    public ExplainReconciliationDifferenceValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(400).WithMessage("Motivul explicației este obligatoriu (cel mult 400 de caractere).");
        RuleFor(x => x.Document).MaximumLength(100).WithMessage("Documentul are cel mult 100 de caractere.");
        RuleFor(x => x.RowVersion).NotEmpty().WithMessage("Versiunea liniei lipsește.");
    }
}

internal sealed class StockReconciliationHandler(StockReconciliationService service, IStockReconciliationStore store, ICurrentContext context, TimeProvider time)
    : ICommandHandler<RunStockReconciliation, StockReconciliationDto>, ICommandHandler<ExplainReconciliationDifference, StockReconciliationDto>,
    IQueryHandler<GetStockReconciliation, StockReconciliationDto?>
{
    private bool Can(int warehouseDimensionId) =>
        context.HasPermission(InventoryPermissions.ReportViewValue, new DimensionRef(DimensionTypes.Warehouse, warehouseDimensionId));

    private async Task<StockReconciliationDto?> LoadAsync(DateOnly? atDate, int? runId, CancellationToken ct)
    {
        var (head, lines) = await store.GetAsync(context.CompanyId, atDate, runId, ct).ConfigureAwait(false);
        if (head is null)
        {
            return null;
        }

        static string M(decimal value) => StockReconciliationService.Money(value);
        return new StockReconciliationDto(head.Id, DateOnly.FromDateTime(head.AtDate), head.RunKind, head.IsBalanced, M(head.StockTotal), M(head.LedgerTotal),
            head.CreatedAt, lines.Where(l => Can(l.WarehouseDimensionId)).Select(l => new StockReconciliationLineDto(l.Id, l.WarehouseId, l.WarehouseCode,
                l.WarehouseName, l.Accounts, M(l.StockValue), M(l.LedgerValue), M(l.Difference),
                l.Causes is null ? [] : JsonSerializer.Deserialize<List<string>>(l.Causes) ?? [], l.IsExplained, l.ExplanationReason, l.ExplanationDocument,
                l.ExplainedByName, l.ExplainedAt, l.RowVersion)
            {
                WarehouseDimensionId = l.WarehouseDimensionId,
            }).ToList());
    }

    public async Task<StockReconciliationDto> Handle(RunStockReconciliation request, CancellationToken cancellationToken)
    {
        var atDate = request.AtDate ?? DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var runId = await service.RunAsync(context.CompanyId, atDate, request.RunKind, context.UserId, cancellationToken).ConfigureAwait(false);
        return (await LoadAsync(null, runId, cancellationToken).ConfigureAwait(false))!;
    }

    public async Task<StockReconciliationDto> Handle(ExplainReconciliationDifference request, CancellationToken cancellationToken)
    {
        var runId = await store.ExplainAsync(context.CompanyId, request.LineId, request.Reason.Trim(), string.IsNullOrWhiteSpace(request.Document)
            ? null : request.Document.Trim(), request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        return (await LoadAsync(null, runId, cancellationToken).ConfigureAwait(false))!;
    }

    public Task<StockReconciliationDto?> Handle(GetStockReconciliation request, CancellationToken cancellationToken) =>
        LoadAsync(request.AtDate, null, cancellationToken);
}
