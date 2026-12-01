using Erp.Core.Contracts;

namespace Erp.Inventory.Contracts;

/// <summary>O gestiune a concordantei: conturile, stocul, contabilitatea, diferenta, cauzele si daca e explicata.</summary>
public sealed record ConcordantaStocLinie(int WarehouseId, string? Accounts, decimal StockValue, decimal LedgerValue, decimal Difference,
    IReadOnlyList<string> Causes, bool IsExplained);

/// <summary>
/// Concordanta stoc–contabilitate calculata (02.05, S7 5.1): jobul zilnic, inchiderea lunii sau la cerere (RunKind 1, 2, 3), cu gestiunile care au
/// diferente. Consumatori: C3 (verificarea la inchidere), Notificari.
/// </summary>
public sealed record ConcordantaStocCalculata(DateOnly AtDate, byte RunKind, bool IsBalanced, IReadOnlyList<ConcordantaStocLinie> Differences)
    : IntegrationEvent;
