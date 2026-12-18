using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Import;

/// <summary>Contarea DVI-ului validat (A6 4.2): blocul Accounting ajunge la C2 cu modelul DVIValidat.</summary>
public sealed class PostCustomsEvents(IDbSession session, Erp.Finance.Contracts.Accounting.IEventAccountingPort accounting) : IIntegrationEventHandler<DVIValidat>
{
    public Task HandleAsync(DVIValidat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0 ? Task.CompletedTask : accounting.PostAsync(evt.EventId, nameof(DVIValidat), evt.CompanyId, evt.Accounting, ct);
    }
}

/// <summary>Contarea stornarii DVI-ului (A6 4.7): semn opus, modelul DVIStornat.</summary>
public sealed class PostCustomsReversalEvents(IDbSession session, Erp.Finance.Contracts.Accounting.IEventAccountingPort accounting) : IIntegrationEventHandler<DVIStornat>
{
    public Task HandleAsync(DVIStornat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null || evt.Accounting.Components.Count == 0 ? Task.CompletedTask : accounting.PostAsync(evt.EventId, nameof(DVIStornat), evt.CompanyId, evt.Accounting, ct);
    }
}
