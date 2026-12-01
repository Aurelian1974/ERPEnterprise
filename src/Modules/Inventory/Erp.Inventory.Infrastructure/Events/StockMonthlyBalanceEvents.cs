using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Inventory.Application.Reports;

namespace Erp.Inventory.Infrastructure.Events;

/// <summary>
/// Soldurile lunare la inchiderea si la redeschiderea lunii (02.05, S7 3.2, 5.2): inchiderea operativa (C3) construieste luna si lunile de refacut;
/// redeschiderea marcheaza de refacut luna ei si urmatoarele. Idempotent: reconstruirea scrie aceleasi solduri.
/// </summary>
public sealed class StockMonthlyBalanceEvents(IStockReportStore store, ICurrentContext context)
    : IIntegrationEventHandler<PerioadaContabilaInchisaOperativ>, IIntegrationEventHandler<PerioadaContabilaRedeschisa>
{
    public Task HandleAsync(PerioadaContabilaInchisaOperativ evt, CancellationToken ct) =>
        store.RefreshAsync(evt.CompanyId, evt.EndDate, context.UserId, ct);

    public Task HandleAsync(PerioadaContabilaRedeschisa evt, CancellationToken ct) => store.InvalidateAsync(evt.CompanyId, evt.StartDate, ct);
}
