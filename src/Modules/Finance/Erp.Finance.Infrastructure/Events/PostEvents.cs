using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;

namespace Erp.Finance.Infrastructure.Events;

/// <summary>
/// Consumatorul contabil (02.02, C2 4.1): fiecare eveniment cu model de contare devine o nota validata sau un rand in coada „De contat”.
/// Idempotent pe EventId (core.InboxProcessed si indexul unic din fin.JournalEntry). Alocarile si avansurile acordate nu produc nota (sunt acoperite de plata si de evenimentele efectelor).
/// </summary>
public sealed class PostEvents(IDbSession session, PostingService posting) :
    IIntegrationEventHandler<FacturaEmisa>, IIntegrationEventHandler<FacturaFurnizorValidata>, IIntegrationEventHandler<IncasareInregistrata>,
    IIntegrationEventHandler<PlataInregistrata>, IIntegrationEventHandler<TvaLaIncasareExigibil>, IIntegrationEventHandler<DiferentaCursInregistrata>,
    IIntegrationEventHandler<CompensareValidata>, IIntegrationEventHandler<DecontCheltuieliValidat>,
    IIntegrationEventHandler<ReevaluareValutaraValidata>, IIntegrationEventHandler<ReevaluareValutaraStornata>, IIntegrationEventHandler<EfectComercialModificat>, IIntegrationEventHandler<DocumentTrezorerieStornat>
{
    /// <summary>
    /// Traducerea fiecarui eveniment contat de Finante in cererea de contare (null = evenimentul nu produce nota), pe numele complet al tipului
    /// din outbox. Aceeasi pentru Worker si pentru „Contează acum” (PostingInTransitStore), ca sa nu difere contarea.
    /// </summary>
    public static readonly IReadOnlyDictionary<Type, Func<IntegrationEvent, PostingRequest?>> Adapters = new Dictionary<Type, Func<IntegrationEvent, PostingRequest?>>
    {
        [typeof(FacturaEmisa)] = e => PostingAdapters.SalesInvoice((FacturaEmisa)e),
        [typeof(FacturaFurnizorValidata)] = e => PostingAdapters.SupplierInvoice((FacturaFurnizorValidata)e),
        [typeof(IncasareInregistrata)] = e => PostingAdapters.Receipt((IncasareInregistrata)e),
        [typeof(PlataInregistrata)] = e => PostingAdapters.Payment((PlataInregistrata)e),
        [typeof(TvaLaIncasareExigibil)] = e => PostingAdapters.VatOnCollection((TvaLaIncasareExigibil)e),
        [typeof(DiferentaCursInregistrata)] = e => PostingAdapters.FxDifference((DiferentaCursInregistrata)e),
        [typeof(CompensareValidata)] = e => PostingAdapters.Compensation((CompensareValidata)e),
        [typeof(DecontCheltuieliValidat)] = e => PostingAdapters.ExpenseReport((DecontCheltuieliValidat)e, DateOnly.FromDateTime(e.OccurredAtUtc)),
        [typeof(ReevaluareValutaraValidata)] = e => PostingAdapters.FxRevaluation((ReevaluareValutaraValidata)e),
        [typeof(ReevaluareValutaraStornata)] = e => PostingAdapters.FxRevaluationReversal((ReevaluareValutaraStornata)e),
        [typeof(EfectComercialModificat)] = e => PostingAdapters.CommercialPaper((EfectComercialModificat)e),
        [typeof(DocumentTrezorerieStornat)] = e => PostingAdapters.TreasuryReversal((DocumentTrezorerieStornat)e),
    };

    /// <summary>Numele consumatorului in core.InboxProcessed (ca in OutboxDispatcher: numele complet al clasei).</summary>
    public static string ConsumerName => typeof(PostEvents).FullName!;

    public Task HandleAsync(FacturaEmisa evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(FacturaFurnizorValidata evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(IncasareInregistrata evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(PlataInregistrata evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(TvaLaIncasareExigibil evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(DiferentaCursInregistrata evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(CompensareValidata evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(DecontCheltuieliValidat evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(ReevaluareValutaraValidata evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(ReevaluareValutaraStornata evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(EfectComercialModificat evt, CancellationToken ct) => Post(evt, ct);

    public Task HandleAsync(DocumentTrezorerieStornat evt, CancellationToken ct) => Post(evt, ct);

    private Task Post(IntegrationEvent evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return Adapters[evt.GetType()](evt) is { } request ? posting.PostAsync(request, ct) : Task.CompletedTask;
    }
}
