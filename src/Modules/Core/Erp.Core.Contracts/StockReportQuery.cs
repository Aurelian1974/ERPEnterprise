namespace Erp.Core.Contracts;

/// <summary>
/// Portul de citire al stocului pentru Raportare si C3 (02.05, S7 6): soldul pe gestiune si cont la o data si concordanta stoc–contabilitate.
/// Implementat de Erp.Inventory; fara Stocuri licentiat nu intoarce nimic.
/// </summary>
public interface IStockReportQuery
{
    Task<IReadOnlyList<StockAccountBalanceDto>> GetAccountBalancesAsync(int companyId, DateOnly atDate, CancellationToken ct);

    Task<StockReconciliationResult> ReconcileAsync(int companyId, DateOnly atDate, CancellationToken ct);
}

/// <summary>Stocul unei gestiuni la o data: contul ei de stoc (din contabilitate), cantitatea si valoarea la cost.</summary>
public sealed record StockAccountBalanceDto(int WarehouseId, string AccountCode, decimal Quantity, decimal Value, decimal? RetailValue);

public sealed record StockReconciliationResult(DateOnly AtDate, bool IsBalanced, IReadOnlyList<StockReconciliationResultLine> Lines);

/// <summary>Concordanta unei gestiuni: conturile, valoarea din stoc si din contabilitate, diferenta (contabilitate − stoc) si cauzele gasite.</summary>
public sealed record StockReconciliationResultLine(int WarehouseId, string AccountCode, decimal StockValue, decimal LedgerValue, decimal Difference,
    IReadOnlyList<string> Causes, bool IsExplained);

/// <summary>Portul fara Stocuri licentiat: niciun sold, concordanta goala.</summary>
public sealed class NoStockReportQuery : IStockReportQuery
{
    public Task<IReadOnlyList<StockAccountBalanceDto>> GetAccountBalancesAsync(int companyId, DateOnly atDate, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<StockAccountBalanceDto>>([]);

    public Task<StockReconciliationResult> ReconcileAsync(int companyId, DateOnly atDate, CancellationToken ct) =>
        Task.FromResult(new StockReconciliationResult(atDate, true, []));
}
