using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Events;

/// <summary>
/// Contarea evenimentelor Mijloacelor fixe (02.15 M2 5.1; C2 4.1): blocul de contare ajunge la C2 prin IEventAccountingPort (modelul tipului de
/// eveniment, idempotent pe EventId, coada „De contat” la esec). Evenimentele fara bloc (preluarea initiala) nu se conteaza.
/// </summary>
public sealed class PostFixedAssetEvents(IEventAccountingPort accounting) : IIntegrationEventHandler<MijlocFixIntrat>, IIntegrationEventHandler<MijlocFixAnulat>,
    IIntegrationEventHandler<InvestitieCostAdaugat>, IIntegrationEventHandler<InvestitieCostStornat>, IIntegrationEventHandler<AmortizareCalculata>,
    IIntegrationEventHandler<AmortizareStornata>, IIntegrationEventHandler<MijlocFixModificat>
{
    public Task HandleAsync(MijlocFixIntrat evt, CancellationToken ct) => Post(evt, nameof(MijlocFixIntrat), evt.Accounting, ct);

    public Task HandleAsync(MijlocFixAnulat evt, CancellationToken ct) => Post(evt, nameof(MijlocFixAnulat), evt.Accounting, ct);

    /// <summary>Manopera proprie a investitiei (M2.5a); factura adaugata nu are bloc (e contata de Achizitii).</summary>
    public Task HandleAsync(InvestitieCostAdaugat evt, CancellationToken ct) => Post(evt, nameof(InvestitieCostAdaugat), evt.Accounting, ct);

    public Task HandleAsync(InvestitieCostStornat evt, CancellationToken ct) => Post(evt, nameof(InvestitieCostStornat), evt.Accounting, ct);

    /// <summary>Amortizarea lunii (M3.5): nota „6811 = 28xx” pe regimul BOOK.</summary>
    public Task HandleAsync(AmortizareCalculata evt, CancellationToken ct) => Post(evt, nameof(AmortizareCalculata), evt.Accounting, ct);

    public Task HandleAsync(AmortizareStornata evt, CancellationToken ct) => Post(evt, nameof(AmortizareStornata), evt.Accounting, ct);

    /// <summary>Operatiile de valoare M4 (modernizarea, M4.2): validarea si stornarea au acelasi model, sumele stornarii vin cu semn opus.</summary>
    public Task HandleAsync(MijlocFixModificat evt, CancellationToken ct) => Post(evt, nameof(MijlocFixModificat), evt.Accounting, ct);

    private Task Post(IntegrationEvent evt, string type, AccountingPayload? payload, CancellationToken ct) =>
        payload is null || payload.Components.Count == 0 ? Task.CompletedTask : accounting.PostAsync(evt.EventId, type, evt.CompanyId, payload, ct);
}
