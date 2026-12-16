using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Inventory.Contracts;

namespace Erp.Inventory.Infrastructure.Events;

/// <summary>
/// Inchiderea lunii in Stocuri (02.05, S3 5.1): cand Finantele inchid perioada (C3, dupa pasii blocanti ai Stocurilor, intre care
/// COST_RECALC_PENDING), Stocurile publica LunaStocInchisa pentru fiecare luna a perioadei, pe firma ei, in tranzactia consumatorului.
/// </summary>
public sealed class PublishStockMonthClosed(IDbSession session, IOutbox outbox) : IIntegrationEventHandler<PerioadaContabilaInchisa>
{
    public async Task HandleAsync(PerioadaContabilaInchisa evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        session.RequireTransaction();
        for (var month = new DateOnly(evt.StartDate.Year, evt.StartDate.Month, 1); month <= evt.EndDate; month = month.AddMonths(1))
        {
            await outbox.EnqueueAsync(new LunaStocInchisa(month.Year, month.Month) { CompanyId = evt.CompanyId }, ct).ConfigureAwait(false);
        }
    }
}
