using Erp.Sales.Application.DeliveryOrders;
using Erp.Sales.Application.Settings;

namespace Erp.Sales.Application.DeliveryNotes;

/// <summary>
/// Inchiderea automata a restului mic (V4 3.3, V3 4.8): dupa un aviz, linia de comanda cu restul liber (fara avize in ciorna si fara pregatire) sub
/// UnderDeliveryAutoClosePct din cantitatea liniei se inchide cu motivul SUBPRAG (tip 2). Pragul 0 = fara inchidere automata.
/// </summary>
public sealed class DeliveryAutoClose(IDeliveryNoteStore notes, IDeliveryOrderStore orders, DeliveryNoteBuilder builder, DeliverySettingsReader settings,
    Erp.Core.Contracts.ICurrentContext context)
{
    public const string ReasonCode = "SUBPRAG";

    public async Task<IReadOnlyList<long>> CloseSmallRestsAsync(IEnumerable<long> orderLineIds, CancellationToken ct)
    {
        var ids = orderLineIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var pct = (await settings.GetAsync(ct).ConfigureAwait(false)).UnderDeliveryAutoClosePct;
        if (pct <= 0m)
        {
            return [];
        }

        var rows = await builder.OrderLinesAsync(ids, ct).ConfigureAwait(false);
        var small = rows.Where(r => r.FreeQtyBase > 0m && r.FreeQtyBase == r.OpenQtyBase && r.FreeQtyBase <= r.QtyBase * pct / 100m).ToList();
        if (small.Count == 0 || await notes.FindReasonAsync(2, ReasonCode, ct).ConfigureAwait(false) is not { } reasonId)
        {
            return [];
        }

        return await orders.CloseOrderRestAsync(context.CompanyId, [.. small.Select(r => new OrderLineRestClose(r.LineId, reasonId))], context.UserId, ct)
            .ConfigureAwait(false);
    }
}
