using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Events;

/// <summary>
/// Contarea evenimentelor Mijloacelor fixe (02.15 M2 5.1; C2 4.1): blocul de contare ajunge la C2 prin IEventAccountingPort (modelul tipului de
/// eveniment, idempotent pe EventId, coada „De contat” la esec). Evenimentele fara bloc (preluarea initiala, bonul de miscare fara analitice) nu se
/// conteaza. Inainte de contare, componentele cu fisa primesc analiticul ei de loc si gestiune (M4.1b).
/// </summary>
public sealed class PostFixedAssetEvents(IDbSession session, IEventAccountingPort accounting, AssetAccountAnalytics analytics) : IIntegrationEventHandler<MijlocFixIntrat>,
    IIntegrationEventHandler<MijlocFixAnulat>, IIntegrationEventHandler<InvestitieCostAdaugat>, IIntegrationEventHandler<InvestitieCostStornat>,
    IIntegrationEventHandler<AmortizareCalculata>, IIntegrationEventHandler<AmortizareStornata>, IIntegrationEventHandler<MijlocFixModificat>,
    IIntegrationEventHandler<MijlocFixMutat>, IIntegrationEventHandler<MijloaceFixeRepartizate>, IIntegrationEventHandler<MijlocFixIesit>,
    IIntegrationEventHandler<ObiectInventarDatInFolosinta>, IIntegrationEventHandler<ObiectInventarScosDinFolosinta>, IIntegrationEventHandler<BunTertMiscat>,
    IIntegrationEventHandler<ObiectInventarMutat>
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

    /// <summary>Bonul de miscare cu analitice pe loc si gestiune (M4.1b): mutarea valorii bruta, a amortizarii si a deprecierii intre analitice.</summary>
    public Task HandleAsync(MijlocFixMutat evt, CancellationToken ct) => Post(evt, nameof(MijlocFixMutat), evt.Accounting, ct);

    /// <summary>Repartizarea soldurilor pe analitice (M4.1c): de pe contul sintetic (analiticul gol) pe analiticul fisei.</summary>
    public Task HandleAsync(MijloaceFixeRepartizate evt, CancellationToken ct) => Post(evt, nameof(MijloaceFixeRepartizate), evt.Accounting, ct);

    /// <summary>Iesirea (M5.1): amortizarea lunii, scoaterea din evidenta si rezerva transferata; stornarea cu sumele de semn opus.</summary>
    public Task HandleAsync(MijlocFixIesit evt, CancellationToken ct) => Post(evt, nameof(MijlocFixIesit), evt.Accounting, ct);

    /// <summary>Darea in folosinta din bonul de consum (M6.1): 8035 debit in afara bilantului, partida simpla; OBF-INI vine fara nota.</summary>
    public Task HandleAsync(ObiectInventarDatInFolosinta evt, CancellationToken ct) => Post(evt, nameof(ObiectInventarDatInFolosinta), evt.Accounting, ct);

    public Task HandleAsync(BunTertMiscat evt, CancellationToken ct) => Post(evt, nameof(BunTertMiscat), evt.Accounting, ct);

    /// <summary>Mutarea cu analiticul 8035 pe persoana (plan 5.1): valoarea trece de pe vechiul detinator pe cel nou; fara analitic, fara nota.</summary>
    public Task HandleAsync(ObiectInventarMutat evt, CancellationToken ct) => Post(evt, nameof(ObiectInventarMutat), evt.Accounting, ct);

    public Task HandleAsync(ObiectInventarScosDinFolosinta evt, CancellationToken ct) =>
        Post(evt, nameof(ObiectInventarScosDinFolosinta), evt.Accounting, ct);

    private async Task Post(IntegrationEvent evt, string type, AccountingPayload? payload, CancellationToken ct)
    {
        session.RequireTransaction();
        if (payload is null || payload.Components.Count == 0)
        {
            return;
        }

        var withAnalytics = await analytics.ApplyAsync(evt.CompanyId, payload, ct).ConfigureAwait(false);
        await accounting.PostAsync(evt.EventId, type, evt.CompanyId, withAnalytics, ct).ConfigureAwait(false);
    }
}
