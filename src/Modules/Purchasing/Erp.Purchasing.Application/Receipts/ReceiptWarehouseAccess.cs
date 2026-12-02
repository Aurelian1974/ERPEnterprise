using Erp.Core.Contracts;
using Erp.Inventory.Contracts;

namespace Erp.Purchasing.Application.Receipts;

/// <summary>
/// Restrângerea avizelor și NIR-urilor pe gestiunile utilizatorului (A4 8: „NIR-urile gestiunilor la care are acces”), ca la Stocuri: dreptul se cere pe
/// dimensiunea gestiunii (DimensionScope). Un document dintr-o gestiune nepermisă răspunde „nu există”, ca să nu-i trădeze existența; listele îl omit.
/// Contextul de sistem (joburi, consumatori) are toate gestiunile.
/// </summary>
public sealed class ReceiptWarehouseAccess(IWarehouseLookup warehouses, ICurrentContext context)
{
    private readonly Dictionary<int, bool> visible = [];

    public async Task<bool> CanSeeAsync(int warehouseId, CancellationToken ct)
    {
        if (visible.TryGetValue(warehouseId, out var known))
        {
            return known;
        }

        var warehouse = await warehouses.GetAsync(warehouseId, ct).ConfigureAwait(false);
        var can = warehouse is not null && warehouse.CompanyId == context.CompanyId
            && context.HasPermission(PurchasingPermissions.ReceiptView, new DimensionRef(DimensionTypes.Warehouse, warehouse.DimensionValueId));
        visible[warehouseId] = can;
        return can;
    }

    /// <summary>Documentul se vede doar dacă gestiunea lui e permisă; altfel eroarea „nu există” a documentului.</summary>
    public async Task EnsureAsync(int warehouseId, Func<ErpException> notFound, CancellationToken ct)
    {
        if (!await CanSeeAsync(warehouseId, ct).ConfigureAwait(false))
        {
            throw notFound();
        }
    }

    public async Task<IReadOnlyList<T>> FilterAsync<T>(IReadOnlyList<T> rows, Func<T, int> warehouseOf, CancellationToken ct)
    {
        foreach (var id in rows.Select(warehouseOf).Distinct())
        {
            await CanSeeAsync(id, ct).ConfigureAwait(false);
        }

        return rows.Count == 0 || rows.All(r => visible[warehouseOf(r)]) ? rows : [.. rows.Where(r => visible[warehouseOf(r)])];
    }
}
