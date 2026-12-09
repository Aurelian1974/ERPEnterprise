using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Events;

/// <summary>
/// Contarea evenimentelor Mijloacelor fixe (02.15 M2 5.1; C2 4.1): blocul de contare ajunge la C2 prin IEventAccountingPort (modelul tipului de
/// eveniment, idempotent pe EventId, coada „De contat” la esec). Evenimentele fara bloc (preluarea initiala) nu se conteaza.
/// </summary>
public sealed class PostFixedAssetEvents(IEventAccountingPort accounting) : IIntegrationEventHandler<MijlocFixIntrat>, IIntegrationEventHandler<MijlocFixAnulat>
{
    public Task HandleAsync(MijlocFixIntrat evt, CancellationToken ct) => Post(evt, nameof(MijlocFixIntrat), evt.Accounting, ct);

    public Task HandleAsync(MijlocFixAnulat evt, CancellationToken ct) => Post(evt, nameof(MijlocFixAnulat), evt.Accounting, ct);

    private Task Post(IntegrationEvent evt, string type, AccountingPayload? payload, CancellationToken ct) =>
        payload is null || payload.Components.Count == 0 ? Task.CompletedTask : accounting.PostAsync(evt.EventId, type, evt.CompanyId, payload, ct);
}
