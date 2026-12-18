using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Inventory.Application.Reports;

namespace Erp.Inventory.Infrastructure.Events;

/// <summary>
/// Soldurile lunare la inchiderea si la redeschiderea lunii (02.05, S7 3.2, 5.2): inchiderea operativa (C3) construieste luna si lunile de refacut si
/// calculeaza concordanta stoc–contabilitate la sfarsitul lunii (S7 3.3, RunKind 2); redeschiderea marcheaza de refacut luna ei si urmatoarele.
/// Idempotent: reconstruirea scrie aceleasi solduri, iar concordanta aceleiasi zile si tip o inlocuieste pe cea anterioara.
/// </summary>
public sealed class StockMonthlyBalanceEvents(IDbSession session, IStockReportStore store, StockReconciliationService reconciliation, ICurrentContext context)
    : IIntegrationEventHandler<PerioadaContabilaInchisaOperativ>, IIntegrationEventHandler<PerioadaContabilaRedeschisa>
{
    public async Task HandleAsync(PerioadaContabilaInchisaOperativ evt, CancellationToken ct)
    {
        session.RequireTransaction();
        await store.RefreshAsync(evt.CompanyId, evt.EndDate, context.UserId, ct).ConfigureAwait(false);
        await reconciliation.RunAsync(evt.CompanyId, evt.EndDate, 2, context.UserId, ct).ConfigureAwait(false);
    }

    public Task HandleAsync(PerioadaContabilaRedeschisa evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return store.InvalidateAsync(evt.CompanyId, evt.StartDate, ct);
    }
}
