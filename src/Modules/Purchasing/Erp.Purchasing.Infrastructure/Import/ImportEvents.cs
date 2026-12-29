using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Import;

/// <summary>
/// Contarea DVI-ului validat (A6 4.2): blocul Accounting ajunge la C2 cu modelul DVIValidat. Importul scutit fara taxe vamale nu are sume de contat, dar ajunge si
/// el la Finante, fiindca baza lui intra in jurnalul de TVA (R211).
/// </summary>
public sealed class PostCustomsEvents(IDbSession session, IEventAccountingPort accounting) : IIntegrationEventHandler<DVIValidat>
{
    public Task HandleAsync(DVIValidat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null ? Task.CompletedTask : accounting.PostAsync(evt.EventId, nameof(DVIValidat), evt.CompanyId, evt.Accounting, ct);
    }
}

/// <summary>Contarea stornarii DVI-ului (A6 4.7): nota si randurile de TVA ale declaratiei, cu semn opus; nimic daca declaratia nu a fost contata (C2 4.2).</summary>
public sealed class PostCustomsReversalEvents(IDbSession session, IEventAccountingPort accounting) : IIntegrationEventHandler<DVIStornat>
{
    public Task HandleAsync(DVIStornat evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return evt.Accounting is null ? Task.CompletedTask : accounting.PostAsync(evt.EventId, nameof(DVIStornat), evt.CompanyId, evt.Accounting, ct);
    }
}
