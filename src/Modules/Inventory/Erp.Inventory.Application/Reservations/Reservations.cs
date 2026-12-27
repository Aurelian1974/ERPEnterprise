using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using FluentValidation;

namespace Erp.Inventory.Application.Reservations;

/// <summary>
/// O rezervare atinsa de o scriere (creare, ajustare, eliberare, expirare): cantitatile dupa scriere (QtyReserved = blocat acum), actiunea din
/// jurnal si cantitatea ferma eliberata (care poate merge la cererile in asteptare).
/// </summary>
public sealed record ReservationChange(long ReservationId, string SourceModule, string SourceDocumentType, long SourceDocumentId, long SourceLineId,
    int WarehouseId, int? DepotId, int ItemVariantId, int? LotId, int? SerialId, byte Kind, decimal QtyRequested, decimal QtyReserved, decimal QtyWaiting,
    decimal QtyConsumed, byte Status, byte Action, decimal QtyFreed);

/// <summary>O miscare inregistrata, data rezervarilor: cheia, cantitatea cu semn si linia a carei rezervare o consuma.</summary>
public sealed record ReservationMove(int WarehouseId, int? DepotId, int ItemVariantId, int? LotId, int? SerialId, decimal QtyBase, bool IsReversal,
    long? ConsumesSourceLineId);

/// <summary>O rezervare devenita Neacoperita: cantitatea descoperita (trecuta in asteptare) si starea dupa.</summary>
public sealed record UncoveredReservation(long ReservationId, decimal QtyUncovered, string SourceModule, string SourceDocumentType, long SourceDocumentId,
    long SourceLineId, int WarehouseId, int ItemVariantId, int? LotId, decimal QtyReserved, decimal QtyWaiting, byte Status);

/// <summary>O cerere in asteptare acoperita (inv.usp_Reservation_AllocateWaiting): cantitatea alocata acum si starea dupa.</summary>
public sealed record AllocatedReservation(long ReservationId, string SourceModule, string SourceDocumentType, long SourceDocumentId, long SourceLineId,
    int WarehouseId, int? DepotId, int ItemVariantId, int? LotId, decimal QtyAllocated, decimal QtyReserved, decimal QtyWaiting, byte Status);

/// <summary>Cheia de stoc pentru alocare si neacoperire: gestiunea, depozitul (0 = fara) si varianta.</summary>
public sealed record StockKeyRef(int WarehouseId, int DepotKey, int ItemVariantId);

/// <summary>Ce declanseaza alocarea: tipul si Id-ul documentului sau al obiectului (pentru jurnal) si textul din eveniment.</summary>
public sealed record AllocationTrigger(string Type, long? Id, string Text);

/// <summary>Regula de rezervare a unui client (S5 7): durata si prioritatea implicita.</summary>
public sealed record PartnerReservationRuleDto(int Id, int PartnerId, string PartnerName, short? ExpiryDays, byte? Priority);

/// <summary>Accesul la rezervari (inv.usp_Reservation_*, inv.usp_PartnerReservationRule_Save).</summary>
public interface IReservationStore
{
    Task<IReadOnlyList<ReservationChange>> UpsertAsync(ReservationRequest request, string? reason, int userId, CancellationToken ct);

    Task<IReadOnlyList<ReservationChange>> ReleaseAsync(int companyId, string sourceModule, long sourceLineId, ReleaseReason reason, string? note, int userId,
        CancellationToken ct);

    Task<IReadOnlyList<UncoveredReservation>> ConsumeAsync(int companyId, string sourceModule, string sourceDocumentType, long sourceDocumentId,
        bool isExternalFact, IReadOnlyList<ReservationMove> moves, int userId, CancellationToken ct);

    Task<IReadOnlyList<AllocatedReservation>> AllocateAsync(int companyId, IReadOnlyCollection<StockKeyRef> keys, int? warehouseId, long? reservationId,
        bool manual, AllocationTrigger trigger, int userId, CancellationToken ct);

    Task<IReadOnlyList<UncoveredReservation>> UncoverAsync(IReadOnlyCollection<StockKeyRef> keys, AllocationTrigger trigger, int userId, CancellationToken ct);

    /// <summary>Cheile pe care un lot are stoc (pentru alocarea sau neacoperirea la schimbarea starii lui).</summary>
    Task<IReadOnlyList<StockKeyRef>> LotKeysAsync(int companyId, int lotId, CancellationToken ct);

    Task<(IReadOnlyList<ReservationChange> Expired, IReadOnlyList<ReservationExpiryLine> Warnings)> ExpireScanAsync(int companyId, DateTime nowUtc, int userId,
        CancellationToken ct);

    Task<IReadOnlyList<PartnerReservationRuleDto>> SaveRuleAsync(int companyId, int partnerId, short? expiryDays, byte? priority, int userId,
        CancellationToken ct);
}

/// <summary>
/// Rezervarile (02.05, S5 3.2, 3.3, 3.6): crearea si ajustarea, eliberarea, consumul la livrare, Neacoperita dupa faptele POS si dupa lotul devenit
/// nedisponibil, alocarea cererilor in asteptare la orice crestere a disponibilului, expirarea; evenimentele RezervareModificata,
/// RezervareNeacoperita, RezervareAlocata si RezervariAproapeDeExpirare in outbox, in tranzactia apelantului.
/// </summary>
public sealed class ReservationService(IReservationStore store, IOutbox outbox, ICurrentContext context)
{
    public async Task<ReservationResult> ReserveAsync(ReservationRequest request, string? reason, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.QtyBase <= 0)
        {
            throw new ErpException(ErpErrorKind.Validation, InventoryErrorCodes.LineQtyInvalid, "Cantitatea rezervării trebuie să fie pozitivă.");
        }

        if (request.SerialId is not null && request.QtyBase != 1)
        {
            throw new ErpException(ErpErrorKind.Validation, InventoryErrorCodes.ReservationSerialQty, "Rezervarea pe serie are cantitatea 1.");
        }

        if (string.IsNullOrWhiteSpace(request.SourceModule) || request.SourceModule.Length > 20 || string.IsNullOrWhiteSpace(request.SourceDocumentType)
            || request.SourceDocumentType.Length > 20 || request.Priority is < 1 or > 9 || !Enum.IsDefined(request.Kind))
        {
            throw new ErpException(ErpErrorKind.Validation, InventoryErrorCodes.ReservationInvalid,
                "Rezervarea cere modulul și tipul documentului sursă, felul (fermă sau provizorie) și prioritatea între 1 și 9.");
        }

        var changes = await store.UpsertAsync(request, reason, context.UserId, ct).ConfigureAwait(false);
        foreach (var change in changes)
        {
            await PublishChangeAsync(request.CompanyId, change, reason, ct).ConfigureAwait(false);
        }

        await AllocateFreedAsync(request.CompanyId, changes, new AllocationTrigger(request.SourceDocumentType, request.SourceDocumentId,
            $"Reducerea rezervării {request.SourceDocumentType} {request.SourceDocumentId}"), ct).ConfigureAwait(false);
        var current = changes[^1];
        return new ReservationResult(current.ReservationId, current.QtyReserved, current.QtyWaiting, (ReservationStatus)current.Status);
    }

    public async Task<IReadOnlyList<ReservationChange>> ReleaseAsync(int companyId, string sourceModule, long sourceLineId, ReleaseReason reason, string? note,
        CancellationToken ct)
    {
        var changes = await store.ReleaseAsync(companyId, sourceModule, sourceLineId, reason, note, context.UserId, ct).ConfigureAwait(false);
        foreach (var change in changes)
        {
            await PublishChangeAsync(companyId, change, note, ct).ConfigureAwait(false);
        }

        await AllocateFreedAsync(companyId, changes, new AllocationTrigger("RELEASE", sourceLineId, "Eliberarea altei rezervări"), ct).ConfigureAwait(false);
        return changes;
    }

    /// <summary>
    /// Dupa inregistrarea miscarilor: consumul rezervarilor liniilor livrate, refuzul iesirii din marfa rezervata, Neacoperita la POS, apoi alocarea
    /// intrarilor catre cererile in asteptare (S5 3.3).
    /// </summary>
    public async Task AfterPostingAsync(StockPostingRequest request, IReadOnlyList<ReservationMove> moves, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(moves);
        var trigger = new AllocationTrigger(request.SourceDocumentType, request.SourceDocumentId,
            $"{request.SourceDocumentType} {request.SourceDocumentNumber}".Trim());
        if (moves.Any(m => m.QtyBase < 0))
        {
            var uncovered = await store.ConsumeAsync(request.CompanyId, request.SourceModule, request.SourceDocumentType, request.SourceDocumentId,
                request.IsExternalFact, moves, context.UserId, ct).ConfigureAwait(false);
            await PublishUncoveredAsync(request.CompanyId, uncovered, trigger.Text, ct).ConfigureAwait(false);
        }

        var inbound = moves.Where(m => m.QtyBase > 0).Select(m => new StockKeyRef(m.WarehouseId, m.DepotId ?? 0, m.ItemVariantId)).Distinct().ToList();
        if (inbound.Count > 0)
        {
            await AllocateAsync(request.CompanyId, inbound, null, null, false, trigger, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Lotul si-a schimbat starea (S5 3.6, 5.2): eliberarea (din carantina sau blocare) aloca marfa cererilor in asteptare; trecerea in carantina,
    /// blocat, expirat sau retras face Neacoperite rezervarile ramase fara marfa (intai cele specifice pe lot).
    /// </summary>
    public async Task AfterLotStatusChangeAsync(int companyId, int lotId, string lotCode, LotStatus from, LotStatus to, CancellationToken ct)
    {
        if (from == to || (from != LotStatus.Available && to != LotStatus.Available))
        {
            return;
        }

        var keys = await store.LotKeysAsync(companyId, lotId, ct).ConfigureAwait(false);
        if (keys.Count == 0)
        {
            return;
        }

        var trigger = new AllocationTrigger("LOT", lotId, $"Lotul {lotCode}: {Describe(from)} → {Describe(to)}");
        if (to == LotStatus.Available)
        {
            await AllocateAsync(companyId, keys, null, null, false, trigger, ct).ConfigureAwait(false);
        }
        else
        {
            var uncovered = await store.UncoverAsync(keys, trigger, context.UserId, ct).ConfigureAwait(false);
            await PublishUncoveredAsync(companyId, uncovered, trigger.Text, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Deblocarea gestiunii (decizia 8): cererile in asteptare ale gestiunii primesc disponibilul.</summary>
    public Task<IReadOnlyList<AllocatedReservation>> AfterWarehouseUnblockedAsync(int companyId, int warehouseId, string warehouseCode, CancellationToken ct) =>
        AllocateAsync(companyId, [], warehouseId, null, false, new AllocationTrigger("WAREHOUSE", warehouseId, $"Deblocarea gestiunii {warehouseCode}"), ct);

    /// <summary>Jobul orar (S5 3.2): rezervarile expirate se elibereaza si marfa merge la cererile in asteptare; avertizarea celor care expira curand.</summary>
    public async Task<int> ExpireAsync(int companyId, DateTime nowUtc, CancellationToken ct)
    {
        var (expired, warnings) = await store.ExpireScanAsync(companyId, nowUtc, context.UserId, ct).ConfigureAwait(false);
        foreach (var change in expired)
        {
            await PublishChangeAsync(companyId, change, "Rezervarea a expirat.", ct).ConfigureAwait(false);
        }

        await AllocateFreedAsync(companyId, expired, new AllocationTrigger("EXPIRY", null, "Expirarea altei rezervări"), ct).ConfigureAwait(false);
        if (warnings.Count > 0)
        {
            await outbox.EnqueueAsync(new RezervariAproapeDeExpirare(warnings) { CompanyId = companyId }, ct).ConfigureAwait(false);
        }

        return expired.Count;
    }

    public async Task<IReadOnlyList<AllocatedReservation>> AllocateAsync(int companyId, IReadOnlyCollection<StockKeyRef> keys, int? warehouseId,
        long? reservationId, bool manual, AllocationTrigger trigger, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        var allocated = await store.AllocateAsync(companyId, keys, warehouseId, reservationId, manual, trigger, context.UserId, ct).ConfigureAwait(false);
        foreach (var a in allocated)
        {
            await outbox.EnqueueAsync(new RezervareAlocata(a.ReservationId, a.SourceModule, a.SourceDocumentType, a.SourceDocumentId, a.SourceLineId,
                a.WarehouseId, a.ItemVariantId, a.LotId, a.QtyAllocated, a.QtyReserved, a.QtyWaiting, (ReservationStatus)a.Status, trigger.Text)
            {
                CompanyId = companyId,
            }, ct).ConfigureAwait(false);
        }

        return allocated;
    }

    private async Task AllocateFreedAsync(int companyId, IReadOnlyList<ReservationChange> changes, AllocationTrigger trigger, CancellationToken ct)
    {
        var keys = changes.Where(c => c.QtyFreed > 0).Select(c => new StockKeyRef(c.WarehouseId, c.DepotId ?? 0, c.ItemVariantId)).Distinct().ToList();
        if (keys.Count > 0)
        {
            await AllocateAsync(companyId, keys, null, null, false, trigger, ct).ConfigureAwait(false);
        }
    }

    private async Task PublishUncoveredAsync(int companyId, IReadOnlyList<UncoveredReservation> uncovered, string cause, CancellationToken ct)
    {
        foreach (var u in uncovered)
        {
            await outbox.EnqueueAsync(new RezervareNeacoperita(u.ReservationId, u.SourceModule, u.SourceDocumentType, u.SourceDocumentId, u.SourceLineId,
                u.WarehouseId, u.ItemVariantId, u.LotId, u.QtyUncovered, cause)
            {
                CompanyId = companyId,
            }, ct).ConfigureAwait(false);
        }
    }

    private static string Describe(LotStatus status) => status switch
    {
        LotStatus.Available => "disponibil",
        LotStatus.Quarantine => "carantină",
        LotStatus.Blocked => "blocat",
        LotStatus.Expired => "expirat",
        _ => "retras",
    };

    public Task PublishChangeAsync(int companyId, ReservationChange c, string? reason, CancellationToken ct) =>
        outbox.EnqueueAsync(new RezervareModificata(c.ReservationId, c.SourceModule, c.SourceDocumentType, c.SourceDocumentId, c.SourceLineId, c.WarehouseId,
            c.DepotId, c.ItemVariantId, c.LotId, c.SerialId, (ReservationKind)c.Kind, c.QtyRequested, c.QtyReserved, c.QtyWaiting, c.QtyConsumed,
            (ReservationStatus)c.Status, reason)
        {
            CompanyId = companyId,
        }, ct);
}

/// <summary>Regula de rezervare a unui client (S5 7; decizia 3): durata si prioritatea implicita; fara amandoua, regula se sterge.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.SettingsManage)]
[Audited("Inv.PartnerReservationRule.Save")]
public sealed record SavePartnerReservationRule(int PartnerId, short? ExpiryDays, byte? Priority) : ICommand<IReadOnlyList<PartnerReservationRuleDto>>;

/// <summary>Jobul orar al rezervarilor pe firma curenta (S5 3.2); rulat de ReservationExpiryJob in contextul de sistem.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.SettingsManage)]
public sealed record ScanReservationExpiry(DateTime NowUtc) : ICommand<int>;

internal sealed class SavePartnerReservationRuleValidator : AbstractValidator<SavePartnerReservationRule>
{
    public SavePartnerReservationRuleValidator()
    {
        RuleFor(x => x.ExpiryDays).InclusiveBetween((short)0, (short)3650).When(x => x.ExpiryDays is not null)
            .WithMessage("Durata rezervării este între 0 și 3650 de zile.");
        RuleFor(x => x.Priority).InclusiveBetween((byte)1, (byte)9).When(x => x.Priority is not null).WithMessage("Prioritatea este între 1 și 9.");
    }
}

internal sealed class ReservationRuleHandler(IReservationStore store, ReservationService service, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SavePartnerReservationRule, IReadOnlyList<PartnerReservationRuleDto>>, ICommandHandler<ScanReservationExpiry, int>
{
    public async Task<IReadOnlyList<PartnerReservationRuleDto>> Handle(SavePartnerReservationRule request, CancellationToken cancellationToken)
    {
        var rules = await store.SaveRuleAsync(context.CompanyId, request.PartnerId, request.ExpiryDays, request.Priority, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Inv.PartnerReservationRule", request.PartnerId, request);
        return rules;
    }

    public Task<int> Handle(ScanReservationExpiry request, CancellationToken cancellationToken) =>
        service.ExpireAsync(context.CompanyId, request.NowUtc, cancellationToken);
}
