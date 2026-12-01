using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Counting;

/// <summary>Un element al perimetrului: o grupa de articole, o varianta sau o zona WMS.</summary>
public sealed record InventoryScopeItem(int? ItemGroupId, int? ItemVariantId, string? BinPrefix);

/// <summary>Un membru al comisiei: 1 presedinte, 2 membru, 3 asista (gestionarul).</summary>
public sealed record CommissionMemberInput(int EmployeeId, byte Role);

public sealed record InventoryCountSaved(long Id, string Number, byte[] RowVersion);

/// <summary>Un inventar in lista (macheta s6-01): starea si progresul numararii (cheile din evidenta numarate in runda 1).</summary>
public sealed record InventoryCountItemDto(long Id, Guid Uid, string Number, int WarehouseId, string WarehouseCode, InventoryCountType CountType, byte ScopeKind,
    CountFreezeMode FreezeMode, bool IsBlind, DateTime? ReferenceAt, InventoryCountStatus Status, DateTime CreatedAt, int BookKeys, int CountedKeys)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int WarehouseDimensionId { get; init; }
}

public sealed record CommissionMemberDto(int EmployeeId, string Name, byte Role);

public sealed record InventoryScopeDto(int? ItemGroupId, string? ItemGroupName, int? ItemVariantId, string? VariantCode, string? BinPrefix);

public sealed record InventoryListDto(int Id, int ListNo, string Name, string? Team, byte Status, int BookKeys, int CountedKeys, int Scans);

/// <summary>Fisa inventarului (macheta s6-01): antetul, comisia, perimetrul, listele.</summary>
public sealed record InventoryCountDto(long Id, Guid Uid, string Number, int WarehouseId, string WarehouseCode, string WarehouseName, int? DepotId,
    InventoryCountType CountType, byte ScopeKind, CountFreezeMode FreezeMode, bool IsBlind, string? DecisionNo, DateOnly? DecisionDate, int? HandoverId,
    long? PreviousCountId, DateTime? ReferenceAt, InventoryCountStatus Status, DateTime? StartedAt, DateTime? CountingClosedAt, string? StartDeclaration,
    string? Notes, int? DecisionFileId, int? MinutesFileId, string? DifferenceNumber, DateOnly? AccountingDate, DateTime? FinalizedAt, byte[] RowVersion,
    IReadOnlyList<CommissionMemberDto> Commission, IReadOnlyList<InventoryScopeDto> Scope, IReadOnlyList<InventoryListDto> Lists)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int WarehouseDimensionId { get; init; }
}

/// <summary>
/// O cheie a listei de numarare (macheta s6-02): articolul, lotul (sau lotul nou gasit), seria, rundele si renumararea ceruta; scripticul doar cu
/// Inv.Count.ViewBook sau dupa inchiderea numararii. Cantitatile ca text, in UM de baza.
/// </summary>
public sealed record InventoryListLineDto(int ItemVariantId, string VariantCode, string VariantName, string? BaseUomCode, int? LotId, string? LotCode,
    string? CkuCode, DateOnly? ExpiryDate, string? NewLotCode, DateOnly? NewExpiryDate, int? SerialId, string? SerialNo, string? BinCode, bool InSnapshot,
    string? BookQty, string? Round1, string? Round2, string? Round3, bool IsCounted, byte? RecountRound, string? FinalQty, bool IsForeignSerial,
    string? ForeignWarehouseCode, string? UnitCost);

/// <summary>O diferenta de inventar (macheta s6-03): faptic − scriptic, costul unitar, valoarea si partile stabilite.</summary>
public sealed record InventoryDifferenceDto(long Id, int ItemVariantId, string VariantCode, string VariantName, int? LotId, string? LotCode, DateOnly? ExpiryDate,
    string? NewLotCode, DateOnly? NewExpiryDate, int? SerialId, string? SerialNo, string? BinCode, string BookQty, string CountedQty, string DiffQty, string UnitCost,
    string DiffValue, bool IsForeignSerial, string ShrinkageQty, string CompensatedQty, string LotCorrectionQty, string ChargeableQty, string NonChargeableQty,
    string? NonChargeableReason, string ReplacementPrice, string UnsettledQty, bool IsDepreciationProposal, string? DepreciationPct,
    string? DepreciationReason, byte[] RowVersion);

/// <summary>Rezultatul unei numarari: linia, cheia rezolvata (lotul gasit sau lotul nou, seria), cantitatea in UM de baza si daca a fost o retrimitere.</summary>
public sealed record CountLineRecorded(long Id, int ListId, byte Round, int ItemVariantId, int? LotId, string? NewLotCode, DateOnly? NewExpiryDate, int? SerialId,
    string QtyBase, bool IsZeroConfirmed, bool IsForeignSerial, bool Replayed);

public sealed record CountStarted(long Id, string Number, byte[] RowVersion, int WarehouseId, InventoryCountType CountType, DateTime ReferenceAt,
    CountFreezeMode FreezeMode, int SnapshotKeys, int Lists, IReadOnlyList<int> ScopeItemVariantIds);

public sealed record CountingClosed(long Id, string Number, byte[] RowVersion, int WarehouseId, int DifferenceLines, string PlusValue, string MinusValue);

/// <summary>O numarare ceruta: cheia (articol, lot dat prin Id sau cod si termen, serie), UM, cantitatea si runda.</summary>
public sealed record CountLineInput(long InventoryCountId, int ListNo, string ClientLineId, byte Round, int ItemVariantId, int? LotId, string? LotCode,
    DateOnly? ExpiryDate, bool ConfirmNewExpiry, int? SerialId, string? SerialNo, int? UomId, decimal Qty, bool IsZeroConfirmed, string? BinCode);

/// <summary>Accesul la date al inventarelor (inv.usp_InventoryCount_*, inv.usp_InventoryList_*, inv.usp_InventoryDifference_List).</summary>
public interface IInventoryCountStore
{
    Task<InventoryCountSaved> SaveAsync(int companyId, SaveInventoryCount command, int userId, CancellationToken ct);

    Task<InventoryCountSaved> SaveCommissionAsync(int companyId, long id, IReadOnlyList<CommissionMemberInput> members, int userId, CancellationToken ct);

    Task<CountStarted> StartAsync(int companyId, long id, byte[] rowVersion, string? declaration, int userId, CancellationToken ct);

    Task<CountLineRecorded> RecordAsync(int companyId, CountLineInput line, int userId, CancellationToken ct);

    Task<int> RequestRecountAsync(int companyId, RequestRecount command, int userId, CancellationToken ct);

    Task CloseListAsync(int companyId, long id, int listNo, bool reopen, int userId, CancellationToken ct);

    Task<CountingClosed> CloseCountingAsync(int companyId, long id, byte[] rowVersion, int userId, CancellationToken ct);

    Task<InventoryCountSaved> CancelAsync(int companyId, long id, byte[] rowVersion, string reason, int userId, CancellationToken ct);

    Task<IReadOnlyList<InventoryCountItemDto>> ListAsync(int companyId, int? warehouseId, bool openOnly, CancellationToken ct);

    Task<InventoryCountDto?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<InventoryListLineDto>> ListLinesAsync(int companyId, long id, int listNo, bool showBook, CancellationToken ct);

    Task<IReadOnlyList<InventoryDifferenceDto>> DifferencesAsync(int companyId, long id, bool nonZeroOnly, CancellationToken ct);
}

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountView)]
public sealed record GetInventoryCounts(int? WarehouseId = null, bool OpenOnly = false) : IQuery<IReadOnlyList<InventoryCountItemDto>>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountView)]
public sealed record GetInventoryCount(long Id) : IQuery<InventoryCountDto>;

/// <summary>O lista de numarare; o vad cei cu Inv.Count.View sau Inv.Count.Enter, iar scripticul doar cu Inv.Count.ViewBook (numararea oarba, S6-A4).</summary>
[Module(InventoryModule.Code)]
[AuthenticatedUser]
public sealed record GetInventoryListLines(long InventoryCountId, int ListNo) : IQuery<IReadOnlyList<InventoryListLineDto>>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountView)]
public sealed record GetInventoryDifferences(long InventoryCountId, bool NonZeroOnly = true) : IQuery<IReadOnlyList<InventoryDifferenceDto>>;

/// <summary>Ciorna inventarului (S6 3.1): gestiunea, tipul, perimetrul, blocarea, decizia.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountManage)]
[Audited("Inv.Count.Save")]
public sealed record SaveInventoryCount(long? Id, int WarehouseId, int? DepotId, InventoryCountType CountType, byte ScopeKind, CountFreezeMode? FreezeMode,
    bool? IsBlind, string? DecisionNo, DateOnly? DecisionDate, int? HandoverId, string? Notes, IReadOnlyList<InventoryScopeItem> Scope, byte[]? RowVersion)
    : ICommand<InventoryCountSaved>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountManage)]
[Audited("Inv.Count.Commission")]
public sealed record SaveInventoryCommission(long Id, IReadOnlyList<CommissionMemberInput> Members) : ICommand<InventoryCountSaved>;

/// <summary>Pornirea (S6 3.1): instantaneul, blocarea, listele si declaratia de inceput a gestionarului.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountManage)]
[Audited("Inv.Count.Start")]
public sealed record StartInventoryCount(long Id, string? StartDeclaration, byte[] RowVersion) : ICommand<CountStarted>;

/// <summary>O numarare pe o lista (S6 3.2), idempotenta pe ClientLineId; cantitatea ca text, in UM aleasa.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountEnter)]
public sealed record RecordCountLine(long InventoryCountId, int ListNo, string ClientLineId, byte Round, int ItemVariantId, int? LotId, string? LotCode,
    DateOnly? ExpiryDate, bool ConfirmNewExpiry, int? SerialId, string? SerialNo, int? UomId, string Qty, bool IsZeroConfirmed, string? BinCode)
    : ICommand<CountLineRecorded>;

/// <summary>Renumararea ceruta de comisie (S6 3.3): o cheie sau toata lista, in runda 2 sau 3.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountManage)]
[Audited("Inv.Count.RequestRecount")]
public sealed record RequestRecount(long InventoryCountId, int? ItemVariantId, int? LotId, int? SerialId, string? BinCode, int? ListNo, byte Round, string? Reason)
    : ICommand<int>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountEnter)]
public sealed record CloseInventoryList(long InventoryCountId, int ListNo, bool Reopen = false) : ICommand<bool>;

/// <summary>Inchiderea numararii (S6 3.4): diferentele si deblocarea.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountManage)]
[Audited("Inv.Count.CloseCounting")]
public sealed record CloseCounting(long Id, byte[] RowVersion) : ICommand<CountingClosed>;

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountManage)]
[Audited("Inv.Count.Cancel")]
public sealed record CancelInventoryCount(long Id, string Reason, byte[] RowVersion) : ICommand<InventoryCountSaved>;

internal sealed class SaveInventoryCountValidator : AbstractValidator<SaveInventoryCount>
{
    public SaveInventoryCountValidator()
    {
        RuleFor(x => x.CountType).IsInEnum().WithMessage("Alegeți tipul inventarului.");
        RuleFor(x => x.ScopeKind).InclusiveBetween((byte)1, (byte)2).WithMessage("Alegeți perimetrul: toată gestiunea sau o selecție.");
        RuleFor(x => x.FreezeMode).IsInEnum().When(x => x.FreezeMode is not null).WithMessage("Alegeți modul de blocare.");
        RuleForEach(x => x.Scope).Must(s => (s.ItemGroupId is null ? 0 : 1) + (s.ItemVariantId is null ? 0 : 1) + (string.IsNullOrWhiteSpace(s.BinPrefix) ? 0 : 1) == 1)
            .WithMessage("Fiecare element al perimetrului e o grupă, un articol sau o zonă.");
        RuleFor(x => x.DecisionNo).MaximumLength(40);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

internal sealed class SaveInventoryCommissionValidator : AbstractValidator<SaveInventoryCommission>
{
    public SaveInventoryCommissionValidator()
    {
        RuleFor(x => x.Members).Must(m => m.Select(x => x.EmployeeId).Distinct().Count() == m.Count).WithMessage("Un angajat apare o singură dată în comisie.");
        RuleForEach(x => x.Members).Must(m => m.Role is >= 1 and <= 3).WithMessage("Rolul e președinte, membru sau asistă.");
    }
}

internal sealed class RecordCountLineValidator : AbstractValidator<RecordCountLine>
{
    public RecordCountLineValidator()
    {
        RuleFor(x => x.ClientLineId).NotEmpty().MaximumLength(64).WithMessage("Linia cere un identificator unic al terminalului (ClientLineId).");
        RuleFor(x => x.Round).InclusiveBetween((byte)1, (byte)3).WithMessage("Runda e 1, 2 sau 3.");
        RuleFor(x => x.Qty).Must(q => Quantity.ParseOptional(q) is >= 0).WithMessage("Cantitatea numărată e un număr pozitiv sau zero.");
    }
}

internal sealed class CancelInventoryCountValidator : AbstractValidator<CancelInventoryCount>
{
    public CancelInventoryCountValidator() => RuleFor(x => x.Reason).NotEmpty().WithMessage("Motivul anulării este obligatoriu.").MaximumLength(400);
}

internal sealed class InventoryCountHandler(IInventoryCountStore store, IOutbox outbox, ICurrentContext context, IPeriodLock periods, TimeProvider time,
    IAuditScope audit)
    : IQueryHandler<GetInventoryCounts, IReadOnlyList<InventoryCountItemDto>>, IQueryHandler<GetInventoryCount, InventoryCountDto>,
    IQueryHandler<GetInventoryListLines, IReadOnlyList<InventoryListLineDto>>, IQueryHandler<GetInventoryDifferences, IReadOnlyList<InventoryDifferenceDto>>,
    ICommandHandler<SaveInventoryCount, InventoryCountSaved>, ICommandHandler<SaveInventoryCommission, InventoryCountSaved>,
    ICommandHandler<StartInventoryCount, CountStarted>, ICommandHandler<RecordCountLine, CountLineRecorded>, ICommandHandler<RequestRecount, int>,
    ICommandHandler<CloseInventoryList, bool>, ICommandHandler<CloseCounting, CountingClosed>, ICommandHandler<CancelInventoryCount, InventoryCountSaved>
{
    private static ErpException NotFound() => ErpException.NotFound("INV_COUNT_NOT_FOUND", "Inventarul nu există în firma curentă sau în gestiunile dumneavoastră.");

    private bool CanSee(string permission, int warehouseDimensionId) =>
        context.HasPermission(permission, new DimensionRef(DimensionTypes.Warehouse, warehouseDimensionId));

    private async Task<InventoryCountDto> EnsureAsync(long id, string permission, CancellationToken ct) =>
        await store.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false) is { } count && CanSee(permission, count.WarehouseDimensionId) ? count : throw NotFound();

    public async Task<IReadOnlyList<InventoryCountItemDto>> Handle(GetInventoryCounts request, CancellationToken cancellationToken) =>
        (await store.ListAsync(context.CompanyId, request.WarehouseId, request.OpenOnly, cancellationToken).ConfigureAwait(false))
        .Where(c => CanSee(InventoryPermissions.CountView, c.WarehouseDimensionId))
        .ToList();

    public Task<InventoryCountDto> Handle(GetInventoryCount request, CancellationToken cancellationToken) =>
        EnsureAsync(request.Id, InventoryPermissions.CountView, cancellationToken);

    public async Task<IReadOnlyList<InventoryListLineDto>> Handle(GetInventoryListLines request, CancellationToken cancellationToken)
    {
        var count = await store.GetAsync(context.CompanyId, request.InventoryCountId, cancellationToken).ConfigureAwait(false);
        if (count is null || !(CanSee(InventoryPermissions.CountView, count.WarehouseDimensionId) || CanSee(InventoryPermissions.CountEnter, count.WarehouseDimensionId)))
        {
            throw NotFound();
        }

        return await store.ListLinesAsync(context.CompanyId, request.InventoryCountId, request.ListNo,
            CanSee(InventoryPermissions.CountViewBook, count.WarehouseDimensionId), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<InventoryDifferenceDto>> Handle(GetInventoryDifferences request, CancellationToken cancellationToken)
    {
        var count = await EnsureAsync(request.InventoryCountId, InventoryPermissions.CountView, cancellationToken).ConfigureAwait(false);
        return count.Status is InventoryCountStatus.Draft or InventoryCountStatus.Counting
            ? []
            : await store.DifferencesAsync(context.CompanyId, request.InventoryCountId, request.NonZeroOnly, cancellationToken).ConfigureAwait(false);
    }

    public async Task<InventoryCountSaved> Handle(SaveInventoryCount request, CancellationToken cancellationToken)
    {
        if (request.Id is { } id)
        {
            await EnsureAsync(id, InventoryPermissions.CountManage, cancellationToken).ConfigureAwait(false);
        }

        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        await EnsureAsync(saved.Id, InventoryPermissions.CountManage, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", saved.Id, request with { RowVersion = null });
        return saved;
    }

    public async Task<InventoryCountSaved> Handle(SaveInventoryCommission request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.Id, InventoryPermissions.CountManage, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveCommissionAsync(context.CompanyId, request.Id, request.Members, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", request.Id, new { request.Members });
        return saved;
    }

    public async Task<CountStarted> Handle(StartInventoryCount request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.Id, InventoryPermissions.CountManage, cancellationToken).ConfigureAwait(false);
        // Diferentele se inregistreaza la data de referinta (S6 regula 8); pornirea in luna inchisa cere deschiderea ei (54662).
        var today = BusinessDay.Today(time);
        if (await periods.IsClosedAsync(context.CompanyId, today, cancellationToken).ConfigureAwait(false))
        {
            throw ErpException.Conflict("INV_COUNT_PERIOD_CLOSED", $"Luna datei {today:dd.MM.yyyy} este închisă; inventarul nu poate porni.");
        }

        var started = await store.StartAsync(context.CompanyId, request.Id, request.RowVersion, request.StartDeclaration?.Trim(), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        await outbox.EnqueueAsync(new InventarPornit(started.Id, started.Number, started.WarehouseId, started.CountType, started.ReferenceAt, started.FreezeMode,
            started.ScopeItemVariantIds) { CompanyId = context.CompanyId }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", request.Id, new { started.ReferenceAt, started.SnapshotKeys, started.Lists });
        return started;
    }

    public async Task<CountLineRecorded> Handle(RecordCountLine request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.InventoryCountId, InventoryPermissions.CountEnter, cancellationToken).ConfigureAwait(false);
        return await store.RecordAsync(context.CompanyId, new CountLineInput(request.InventoryCountId, request.ListNo, request.ClientLineId.Trim(), request.Round,
            request.ItemVariantId, request.LotId, string.IsNullOrWhiteSpace(request.LotCode) ? null : request.LotCode.Trim(), request.ExpiryDate,
            request.ConfirmNewExpiry, request.SerialId, string.IsNullOrWhiteSpace(request.SerialNo) ? null : request.SerialNo.Trim(), request.UomId,
            Quantity.ParseOptional(request.Qty) ?? 0, request.IsZeroConfirmed, string.IsNullOrWhiteSpace(request.BinCode) ? null : request.BinCode.Trim()),
            context.UserId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> Handle(RequestRecount request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.InventoryCountId, InventoryPermissions.CountManage, cancellationToken).ConfigureAwait(false);
        var requested = await store.RequestRecountAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", request.InventoryCountId, request);
        return requested;
    }

    public async Task<bool> Handle(CloseInventoryList request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.InventoryCountId, InventoryPermissions.CountEnter, cancellationToken).ConfigureAwait(false);
        await store.CloseListAsync(context.CompanyId, request.InventoryCountId, request.ListNo, request.Reopen, context.UserId, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<CountingClosed> Handle(CloseCounting request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.Id, InventoryPermissions.CountManage, cancellationToken).ConfigureAwait(false);
        var closed = await store.CloseCountingAsync(context.CompanyId, request.Id, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", request.Id, new { closed.DifferenceLines, closed.PlusValue, closed.MinusValue });
        return closed;
    }

    public async Task<InventoryCountSaved> Handle(CancelInventoryCount request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.Id, InventoryPermissions.CountManage, cancellationToken).ConfigureAwait(false);
        var saved = await store.CancelAsync(context.CompanyId, request.Id, request.RowVersion, request.Reason.Trim(), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", request.Id, new { request.Reason });
        return saved;
    }
}
