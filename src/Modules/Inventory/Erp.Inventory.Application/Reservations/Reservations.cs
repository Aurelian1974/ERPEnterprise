using Erp.Core.Contracts;
using Erp.Inventory.Contracts;

namespace Erp.Inventory.Application.Reservations;

/// <summary>O rezervare atinsa de o scriere (creare, ajustare, eliberare): cantitatile dupa scriere (QtyReserved = blocat acum) si actiunea din jurnal.</summary>
public sealed record ReservationChange(long ReservationId, string SourceModule, string SourceDocumentType, long SourceDocumentId, long SourceLineId,
    int WarehouseId, int? DepotId, int ItemVariantId, int? LotId, int? SerialId, byte Kind, decimal QtyRequested, decimal QtyReserved, decimal QtyWaiting,
    decimal QtyConsumed, byte Status, byte Action);

/// <summary>O miscare inregistrata, data rezervarilor: cheia, cantitatea cu semn si linia a carei rezervare o consuma.</summary>
public sealed record ReservationMove(int WarehouseId, int? DepotId, int ItemVariantId, int? LotId, int? SerialId, decimal QtyBase, bool IsReversal,
    long? ConsumesSourceLineId);

/// <summary>O rezervare devenita Neacoperita: cantitatea descoperita (trecuta in asteptare) si starea dupa.</summary>
public sealed record UncoveredReservation(long ReservationId, decimal QtyUncovered, string SourceModule, string SourceDocumentType, long SourceDocumentId,
    long SourceLineId, int WarehouseId, int ItemVariantId, int? LotId, decimal QtyReserved, decimal QtyWaiting, byte Status);

/// <summary>Accesul la rezervari (inv.usp_Reservation_Upsert, _Release, _Consume).</summary>
public interface IReservationStore
{
    Task<IReadOnlyList<ReservationChange>> UpsertAsync(ReservationRequest request, string? reason, int userId, CancellationToken ct);

    Task<IReadOnlyList<ReservationChange>> ReleaseAsync(int companyId, string sourceModule, long sourceLineId, ReleaseReason reason, string? note, int userId,
        CancellationToken ct);

    Task<IReadOnlyList<UncoveredReservation>> ConsumeAsync(int companyId, string sourceModule, string sourceDocumentType, long sourceDocumentId,
        bool isExternalFact, IReadOnlyList<ReservationMove> moves, int userId, CancellationToken ct);
}

/// <summary>
/// Rezervarile (02.05, S5 3.2, 3.3, 3.6): crearea si ajustarea, eliberarea, consumul la livrare si marcarea Neacoperita dupa faptele POS, cu
/// evenimentele RezervareModificata si RezervareNeacoperita in outbox, in tranzactia apelantului.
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
            await PublishAsync(request.CompanyId, change, reason, ct).ConfigureAwait(false);
        }

        var current = changes[^1];
        return new ReservationResult(current.ReservationId, current.QtyReserved, current.QtyWaiting, (ReservationStatus)current.Status);
    }

    public async Task<IReadOnlyList<ReservationChange>> ReleaseAsync(int companyId, string sourceModule, long sourceLineId, ReleaseReason reason, string? note,
        CancellationToken ct)
    {
        var changes = await store.ReleaseAsync(companyId, sourceModule, sourceLineId, reason, note, context.UserId, ct).ConfigureAwait(false);
        foreach (var change in changes)
        {
            await PublishAsync(companyId, change, note, ct).ConfigureAwait(false);
        }

        return changes;
    }

    /// <summary>Dupa inregistrarea miscarilor: consumul rezervarilor liniilor livrate, refuzul iesirii din marfa rezervata, Neacoperita la POS.</summary>
    public async Task AfterPostingAsync(StockPostingRequest request, IReadOnlyList<ReservationMove> moves, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(moves);
        if (moves.All(m => m.QtyBase > 0))
        {
            return;
        }

        var uncovered = await store.ConsumeAsync(request.CompanyId, request.SourceModule, request.SourceDocumentType, request.SourceDocumentId,
            request.IsExternalFact, moves, context.UserId, ct).ConfigureAwait(false);
        foreach (var u in uncovered)
        {
            await outbox.EnqueueAsync(new RezervareNeacoperita(u.ReservationId, u.SourceModule, u.SourceDocumentType, u.SourceDocumentId, u.SourceLineId,
                u.WarehouseId, u.ItemVariantId, u.LotId, u.QtyUncovered, $"{request.SourceDocumentType} {request.SourceDocumentNumber}".Trim())
            {
                CompanyId = request.CompanyId,
            }, ct).ConfigureAwait(false);
        }
    }

    private Task PublishAsync(int companyId, ReservationChange c, string? reason, CancellationToken ct) =>
        outbox.EnqueueAsync(new RezervareModificata(c.ReservationId, c.SourceModule, c.SourceDocumentType, c.SourceDocumentId, c.SourceLineId, c.WarehouseId,
            c.DepotId, c.ItemVariantId, c.LotId, c.SerialId, (ReservationKind)c.Kind, c.QtyRequested, c.QtyReserved, c.QtyWaiting, c.QtyConsumed,
            (ReservationStatus)c.Status, reason)
        {
            CompanyId = companyId,
        }, ct);
}
