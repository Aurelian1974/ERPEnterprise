using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Reservations;

/// <summary>O rezervare in liste (machetele s5-02, s5-03); cantitatile ca text, in UM de baza.</summary>
public sealed record ReservationItemDto(long Id, ReservationKind Kind, ReservationStatus Status, int WarehouseId, string WarehouseCode, int? DepotId,
    int ItemVariantId, string VariantCode, string VariantName, int? LotId, string? LotCode, int? SerialId, string? SerialNo, string SourceModule,
    string SourceDocumentType, long SourceDocumentId, long SourceLineId, int? PartnerId, string? PartnerName, DateOnly RequiredDate, byte Priority,
    string QtyRequested, string QtyReserved, string QtyWaiting, string QtyConsumed, DateTime? ExpiresAt, DateTime CreatedAt, string? Reason, byte[] RowVersion)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int WarehouseDimensionId { get; init; }
}

/// <summary>O intrare din jurnalul rezervarii: actiunea (1 creare … 11 prioritate), schimbarea blocatului si starea dupa.</summary>
public sealed record ReservationLogDto(long Id, DateTime CreatedAt, byte Action, string QtyDelta, string QtyReserved, string QtyWaiting, string QtyConsumed,
    ReservationStatus Status, long? RelatedReservationId, string? SourceDocumentType, long? SourceDocumentId, string? Reason, string? UserName);

/// <summary>Fisa rezervarii (S5 3.2; macheta s5-02): rezervarea si jurnalul ei.</summary>
public sealed record ReservationDetailDto(ReservationItemDto Reservation, IReadOnlyList<ReservationLogDto> Log);

/// <summary>Disponibilul unui SKU pe o gestiune (S5 3.1; macheta s5-01).</summary>
public sealed record AvailabilityRowDto(int WarehouseId, string WarehouseCode, string WarehouseName, int? DepotId, bool IsBlocked, string OnHand,
    string Unavailable, string Reserved, string Available, string Waiting, string InTransitIn)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int WarehouseDimensionId { get; init; }
}

/// <summary>Citirile si schimbarile interne ale rezervarilor (inv.usp_Reservation_List, _Get, _Change, _TakeOver, inv.usp_Availability_Get).</summary>
public interface IReservationQueries
{
    Task<IReadOnlyList<ReservationItemDto>> ListAsync(int companyId, int? warehouseId, int? itemVariantId, int? partnerId, ReservationStatus? status,
        bool openOnly, bool waitingOnly, CancellationToken ct);

    Task<ReservationDetailDto?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<AvailabilityRowDto>> AvailabilityAsync(int companyId, int itemVariantId, int? depotId, CancellationToken ct);

    Task<long> NextManualLineAsync(CancellationToken ct);

    Task<ReservationChange> ChangeAsync(int companyId, long id, byte action, DateTime? expiresAt, byte? priority, string? reason, byte[] rowVersion, int userId,
        CancellationToken ct);

    Task<(ReservationChange Source, ReservationChange Target, string? TakenBy)> TakeOverAsync(int companyId, long sourceId, long targetId, decimal qty,
        string reason, int userId, CancellationToken ct);
}

/// <summary>Rezervarile vazute de utilizator: in limita gestiunilor permise (scope pe dimensiunea „gestiune”).</summary>
public static class ReservationAccess
{
    public static bool CanSee(ICurrentContext context, string permission, int warehouseDimensionId) =>
        context.HasPermission(permission, new DimensionRef(DimensionTypes.Warehouse, warehouseDimensionId));

    public static async Task<ReservationDetailDto> EnsureAsync(IReservationQueries queries, ICurrentContext context, string permission, long id,
        CancellationToken ct) =>
        await queries.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false) is { } detail
            && CanSee(context, permission, detail.Reservation.WarehouseDimensionId)
            ? detail
            : throw ErpException.NotFound("INV_RESERVATION_NOT_FOUND", "Rezervarea nu există în firma curentă sau în gestiunile dumneavoastră.");
}

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReservationView)]
public sealed record GetReservations(int? WarehouseId = null, int? ItemVariantId = null, int? PartnerId = null, ReservationStatus? Status = null,
    bool OpenOnly = true, bool WaitingOnly = false) : IQuery<IReadOnlyList<ReservationItemDto>>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReservationView)]
public sealed record GetReservation(long Id) : IQuery<ReservationDetailDto>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.AvailabilityView)]
public sealed record GetAvailability(int ItemVariantId, int? DepotId = null) : IQuery<IReadOnlyList<AvailabilityRowDto>>;

/// <summary>Rezervarea manuala (S5 3.2; ecranul s5-02): pentru un client sau un eveniment, cu motiv; ferma sau provizorie, generica sau pe lot/serie.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReservationManual)]
[Audited("Inv.Reservation.Create")]
public sealed record CreateManualReservation(int WarehouseId, int? DepotId, int ItemVariantId, int? LotId, int? SerialId, string Qty, ReservationKind Kind,
    int? PartnerId, DateOnly RequiredDate, byte? Priority, DateTime? ExpiresAt, string Reason) : ICommand<ReservationDetailDto>;

/// <summary>Prelungirea rezervarii (S5 3.2; decizia 3), pana la noua data de expirare (UTC).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReservationExtend)]
[Audited("Inv.Reservation.Extend")]
public sealed record ExtendReservation(long Id, DateTime ExpiresAt, byte[] RowVersion) : ICommand<ReservationDetailDto>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReservationPriority)]
[Audited("Inv.Reservation.Priority")]
public sealed record ChangeReservationPriority(long Id, byte Priority, byte[] RowVersion) : ICommand<ReservationDetailDto>;

/// <summary>Anularea unei rezervari, cu motiv; marfa eliberata merge la cererile in asteptare (S5 3.6).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReservationManual)]
[Audited("Inv.Reservation.Cancel")]
public sealed record CancelReservation(long Id, string Reason, byte[] RowVersion) : ICommand<ReservationDetailDto>;

/// <summary>Alocarea manuala a unei cereri in asteptare (S5 3.3; ecranul s5-03), si cand alocarea automata e oprita pe firma.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReservationAllocateManual)]
[Audited("Inv.Reservation.Allocate")]
public sealed record AllocateWaitingReservation(long Id) : ICommand<ReservationDetailDto>;

/// <summary>
/// Preluarea unei rezervari pentru o comanda urgenta (S5 3.5; decizia 5; ecranul s5-05): doar cu Inv.Reservation.Override si motiv; sursa trece in
/// asteptare pentru cantitatea pierduta, iar agentul ei e notificat (RezervarePreluata).
/// </summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ReservationOverride)]
[Audited("Inv.Reservation.TakeOver")]
public sealed record TakeOverReservation(long SourceId, long TargetId, string Qty, string Reason) : ICommand<ReservationDetailDto>;

internal sealed class CreateManualReservationValidator : AbstractValidator<CreateManualReservation>
{
    public CreateManualReservationValidator()
    {
        RuleFor(x => x.Qty).Must(q => Quantity.ParseOptional(q) is > 0).WithMessage("Cantitatea rezervării trebuie să fie pozitivă.");
        RuleFor(x => x.Kind).IsInEnum().WithMessage("Alegeți felul rezervării.");
        RuleFor(x => x.Priority).InclusiveBetween((byte)1, (byte)9).When(x => x.Priority is not null).WithMessage("Prioritatea este între 1 și 9.");
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Motivul rezervării manuale este obligatoriu.").MaximumLength(400);
    }
}

internal sealed class ChangeReservationPriorityValidator : AbstractValidator<ChangeReservationPriority>
{
    public ChangeReservationPriorityValidator() =>
        RuleFor(x => x.Priority).InclusiveBetween((byte)1, (byte)9).WithMessage("Prioritatea este între 1 și 9.");
}

internal sealed class CancelReservationValidator : AbstractValidator<CancelReservation>
{
    public CancelReservationValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Motivul anulării este obligatoriu.").MaximumLength(400);
}

internal sealed class TakeOverReservationValidator : AbstractValidator<TakeOverReservation>
{
    public TakeOverReservationValidator()
    {
        RuleFor(x => x.Qty).Must(q => Quantity.ParseOptional(q) is > 0).WithMessage("Cantitatea preluată trebuie să fie pozitivă.");
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Preluarea cere motivul.").MaximumLength(400);
        RuleFor(x => x.TargetId).NotEqual(x => x.SourceId).WithMessage("Alegeți o altă rezervare de la care se preia.");
    }
}

internal sealed class ReservationHandler(IReservationQueries queries, ReservationService service, IOutbox outbox, ICurrentContext context, IAuditScope audit)
    : IQueryHandler<GetReservations, IReadOnlyList<ReservationItemDto>>, IQueryHandler<GetReservation, ReservationDetailDto>,
    IQueryHandler<GetAvailability, IReadOnlyList<AvailabilityRowDto>>, ICommandHandler<CreateManualReservation, ReservationDetailDto>,
    ICommandHandler<ExtendReservation, ReservationDetailDto>, ICommandHandler<ChangeReservationPriority, ReservationDetailDto>,
    ICommandHandler<CancelReservation, ReservationDetailDto>, ICommandHandler<AllocateWaitingReservation, ReservationDetailDto>,
    ICommandHandler<TakeOverReservation, ReservationDetailDto>
{
    public async Task<IReadOnlyList<ReservationItemDto>> Handle(GetReservations request, CancellationToken cancellationToken) =>
        (await queries.ListAsync(context.CompanyId, request.WarehouseId, request.ItemVariantId, request.PartnerId, request.Status, request.OpenOnly,
            request.WaitingOnly, cancellationToken).ConfigureAwait(false))
        .Where(r => ReservationAccess.CanSee(context, InventoryPermissions.ReservationView, r.WarehouseDimensionId))
        .ToList();

    public Task<ReservationDetailDto> Handle(GetReservation request, CancellationToken cancellationToken) =>
        ReservationAccess.EnsureAsync(queries, context, InventoryPermissions.ReservationView, request.Id, cancellationToken);

    public async Task<IReadOnlyList<AvailabilityRowDto>> Handle(GetAvailability request, CancellationToken cancellationToken) =>
        (await queries.AvailabilityAsync(context.CompanyId, request.ItemVariantId, request.DepotId, cancellationToken).ConfigureAwait(false))
        .Where(r => ReservationAccess.CanSee(context, InventoryPermissions.AvailabilityView, r.WarehouseDimensionId))
        .ToList();

    public async Task<ReservationDetailDto> Handle(CreateManualReservation request, CancellationToken cancellationToken)
    {
        var line = await queries.NextManualLineAsync(cancellationToken).ConfigureAwait(false);
        var result = await service.ReserveAsync(new ReservationRequest(context.CompanyId, ReservationSources.Manual, ReservationSources.Manual, line, line,
            request.DepotId, request.WarehouseId, request.ItemVariantId, request.LotId, request.SerialId, Quantity.ParseOptional(request.Qty) ?? 0, request.Kind,
            request.PartnerId, request.RequiredDate, request.Priority, request.ExpiresAt, true), request.Reason.Trim(), cancellationToken).ConfigureAwait(false);
        // Gestiunea din afara scope-ului utilizatorului: refuz, cu anularea tranzactiei.
        var detail = await ReservationAccess.EnsureAsync(queries, context, InventoryPermissions.ReservationManual, result.ReservationId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Inv.Reservation", result.ReservationId, new { request.WarehouseId, request.ItemVariantId, request.Qty, request.Kind, request.Reason });
        return detail;
    }

    public Task<ReservationDetailDto> Handle(ExtendReservation request, CancellationToken cancellationToken) =>
        ChangeAsync(request.Id, InventoryPermissions.ReservationExtend, 10, request.ExpiresAt, null, null, request.RowVersion, cancellationToken);

    public Task<ReservationDetailDto> Handle(ChangeReservationPriority request, CancellationToken cancellationToken) =>
        ChangeAsync(request.Id, InventoryPermissions.ReservationPriority, 11, null, request.Priority, null, request.RowVersion, cancellationToken);

    public Task<ReservationDetailDto> Handle(CancelReservation request, CancellationToken cancellationToken) =>
        ChangeAsync(request.Id, InventoryPermissions.ReservationManual, 6, null, null, request.Reason.Trim(), request.RowVersion, cancellationToken);

    public async Task<ReservationDetailDto> Handle(AllocateWaitingReservation request, CancellationToken cancellationToken)
    {
        await ReservationAccess.EnsureAsync(queries, context, InventoryPermissions.ReservationAllocateManual, request.Id, cancellationToken).ConfigureAwait(false);
        await service.AllocateAsync(context.CompanyId, [], null, request.Id, true, new AllocationTrigger("MANUAL", request.Id, "Alocare manuală"),
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.Reservation", request.Id);
        return await queries.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("INV_RESERVATION_NOT_FOUND", "Rezervarea nu există în firma curentă.");
    }

    public async Task<ReservationDetailDto> Handle(TakeOverReservation request, CancellationToken cancellationToken)
    {
        var source = await ReservationAccess.EnsureAsync(queries, context, InventoryPermissions.ReservationOverride, request.SourceId, cancellationToken)
            .ConfigureAwait(false);
        await ReservationAccess.EnsureAsync(queries, context, InventoryPermissions.ReservationOverride, request.TargetId, cancellationToken).ConfigureAwait(false);
        var qty = Quantity.ParseOptional(request.Qty) ?? 0;
        var reason = request.Reason.Trim();
        var (from, to, takenBy) = await queries.TakeOverAsync(context.CompanyId, request.SourceId, request.TargetId, qty, reason, context.UserId,
            cancellationToken).ConfigureAwait(false);
        await service.PublishChangeAsync(context.CompanyId, from, reason, cancellationToken).ConfigureAwait(false);
        await service.PublishChangeAsync(context.CompanyId, to, reason, cancellationToken).ConfigureAwait(false);
        // Notificarea agentului comenzii sursa (S5 3.5): cine a preluat, pentru ce comanda si de ce.
        await outbox.EnqueueAsync(new RezervarePreluata(from.ReservationId, from.SourceModule, from.SourceDocumentType, from.SourceDocumentId, from.SourceLineId,
            to.ReservationId, to.SourceModule, to.SourceDocumentType, to.SourceDocumentId, source.Reservation.WarehouseId, source.Reservation.ItemVariantId, qty,
            context.UserId, takenBy ?? string.Empty, reason) { CompanyId = context.CompanyId }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.Reservation", request.TargetId, new { request.SourceId, request.Qty, request.Reason });
        return await queries.GetAsync(context.CompanyId, request.TargetId, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("INV_RESERVATION_NOT_FOUND", "Rezervarea nu există în firma curentă.");
    }

    private async Task<ReservationDetailDto> ChangeAsync(long id, string permission, byte action, DateTime? expiresAt, byte? priority, string? reason,
        byte[] rowVersion, CancellationToken ct)
    {
        await ReservationAccess.EnsureAsync(queries, context, permission, id, ct).ConfigureAwait(false);
        var change = await queries.ChangeAsync(context.CompanyId, id, action, expiresAt, priority, reason, rowVersion, context.UserId, ct).ConfigureAwait(false);
        await service.PublishChangeAsync(context.CompanyId, change, reason, ct).ConfigureAwait(false);
        if (change.QtyFreed > 0)
        {
            await service.AllocateAsync(context.CompanyId, [new StockKeyRef(change.WarehouseId, change.DepotId ?? 0, change.ItemVariantId)], null, null, false,
                new AllocationTrigger("CANCEL", id, "Anularea altei rezervări"), ct).ConfigureAwait(false);
        }

        audit.Describe("Inv.Reservation", id, new { Action = action, ExpiresAt = expiresAt, Priority = priority, Reason = reason });
        return await queries.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false)
            ?? throw ErpException.NotFound("INV_RESERVATION_NOT_FOUND", "Rezervarea nu există în firma curentă.");
    }
}

/// <summary>Modulele sursa ale rezervarilor create in Stocuri.</summary>
public static class ReservationSources
{
    public const string Manual = "MANUAL";
}
