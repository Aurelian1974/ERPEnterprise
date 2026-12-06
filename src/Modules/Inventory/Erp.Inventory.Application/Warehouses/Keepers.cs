using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using FluentValidation;

namespace Erp.Inventory.Application.Warehouses;

/// <summary>Un gestionar al gestiunii, cu perioada lui (S1 3.2; macheta s1-02). LeaveDate = plecarea angajatului din firma.</summary>
public sealed record WarehouseKeeperDto(int Id, int EmployeeId, string EmployeeName, byte Role, DateOnly ValidFrom, DateOnly? ValidTo,
    string? GuaranteeNote, int? HandoverId, DateOnly? LeaveDate, byte[] RowVersion);

/// <summary>O predare-primire a gestiunii (S1 3.2). Status: 1 Ciorna, 2 Inventar in curs, 3 Finalizata, 4 Anulata.</summary>
public sealed record WarehouseHandoverDto(int Id, DateOnly HandoverDate, int? FromEmployeeId, string? FromEmployeeName, int ToEmployeeId,
    string ToEmployeeName, bool RequiresCount, int? InventoryCountId, byte Status, string? Notes, DateTime? CompletedAt, byte[] RowVersion);

/// <summary>Un angajat activ al firmei, pentru alegerea gestionarului.</summary>
public sealed record KeeperEmployeeDto(int Id, string Name, DateOnly? LeaveDate);

/// <summary>Tab-ul Gestionari: gestionarii, predarile si angajatii care pot fi alesi.</summary>
public sealed record WarehouseKeepersDto(IReadOnlyList<WarehouseKeeperDto> Keepers, IReadOnlyList<WarehouseHandoverDto> Handovers,
    IReadOnlyList<KeeperEmployeeDto> Employees);

/// <summary>Rezultatul finalizarii unei predari: datele evenimentului GestionarSchimbat.</summary>
public sealed record HandoverCompleted(int Id, byte[] RowVersion, int WarehouseId, DateOnly HandoverDate, int? FromEmployeeId, int ToEmployeeId,
    int? InventoryCountId);

public sealed record WarehouseKeeperRecord(int? Id, int WarehouseId, int EmployeeId, byte Role, DateOnly ValidFrom, DateOnly? ValidTo,
    string? GuaranteeNote, byte[]? RowVersion);

/// <summary>Un gestionar a carui plecare din firma se apropie (S1 3.2): gestiunea, rolul (1 titular, 2 inlocuitor), angajatul si data plecarii.</summary>
public sealed record LeavingKeeperDto(int WarehouseId, string WarehouseCode, byte Role, int EmployeeId, string EmployeeName, DateOnly LeaveDate);

/// <summary>
/// Jobul zilnic al gestionarilor (S1 3.2; 02.01, 4.7): contabilul de stocuri e notificat cu 10 zile inainte de plecarea gestionarului si in ziua plecarii;
/// rulat de KeeperLeavingJob in contextul de sistem. Intoarce numarul de notificari create.
/// </summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.WarehouseKeeper)]
public sealed record NotifyLeavingKeepers(DateOnly Today) : ICommand<int>;

/// <summary>Accesul la date pentru gestionari si predari (inv.usp_WarehouseKeeper_*, inv.usp_WarehouseHandover_*).</summary>
public interface IWarehouseKeeperStore
{
    /// <summary>Gestionarii activi azi a caror angajat pleaca din firma in cel mult <paramref name="days"/> zile (notificarea contabilului de stocuri).</summary>
    Task<IReadOnlyList<LeavingKeeperDto>> ListLeavingAsync(int companyId, DateOnly today, int days, CancellationToken ct);

    Task<WarehouseKeepersDto> ListAsync(int companyId, int warehouseId, CancellationToken ct);

    Task<InventorySaved> SaveKeeperAsync(int companyId, WarehouseKeeperRecord keeper, int userId, CancellationToken ct);

    Task<InventorySaved> StartHandoverAsync(int companyId, int warehouseId, DateOnly handoverDate, int toEmployeeId, string? notes, int userId,
        CancellationToken ct);

    Task<HandoverCompleted> CompleteHandoverAsync(int companyId, int id, byte[] rowVersion, int userId, CancellationToken ct);

    Task<InventorySaved> CancelHandoverAsync(int companyId, int id, byte[] rowVersion, int userId, CancellationToken ct);
}

/// <summary>Gestionarii si predarile unei gestiuni (S1 3.2; macheta s1-02).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.WarehouseView)]
public sealed record GetWarehouseKeepers(int WarehouseId) : IQuery<WarehouseKeepersDto>;

/// <summary>Adauga sau modifica un gestionar (titular sau inlocuitor) cu perioada lui; titularii nu se suprapun (54009).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.WarehouseKeeper)]
[Audited("Inv.WarehouseKeeper.Save")]
public sealed record SaveWarehouseKeeper(int? Id, int WarehouseId, int EmployeeId, byte Role, DateOnly ValidFrom, DateOnly? ValidTo,
    string? GuaranteeNote, byte[]? RowVersion) : ICommand<InventorySaved>;

/// <summary>Porneste predarea-primirea (S1 4.2); cu inventar obligatoriu gestiunea se blocheaza.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.WarehouseKeeper)]
[Audited("Inv.WarehouseHandover.Start")]
public sealed record StartHandover(int WarehouseId, DateOnly HandoverDate, int ToEmployeeId, string? Notes) : ICommand<InventorySaved>;

/// <summary>Finalizeaza predarea (S1 4.2 pasul 4): perioadele gestionarilor, deblocarea, GestionarSchimbat.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.WarehouseKeeper)]
[Audited("Inv.WarehouseHandover.Complete")]
public sealed record CompleteHandover(int Id, byte[] RowVersion) : ICommand<InventorySaved>;

/// <summary>Anuleaza o predare in curs; gestionarii raman neschimbati.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.WarehouseKeeper)]
[Audited("Inv.WarehouseHandover.Cancel")]
public sealed record CancelHandover(int Id, byte[] RowVersion) : ICommand<InventorySaved>;

internal sealed class SaveWarehouseKeeperValidator : AbstractValidator<SaveWarehouseKeeper>
{
    public SaveWarehouseKeeperValidator()
    {
        RuleFor(x => x.Role).InclusiveBetween((byte)1, (byte)2).WithMessage("Alegeți rolul: titular sau înlocuitor.");
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).When(x => x.ValidTo is not null)
            .WithMessage("Perioada nu se poate încheia înainte să înceapă.");
        RuleFor(x => x.GuaranteeNote).MaximumLength(500).WithMessage("Nota are cel mult 500 de caractere.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class StartHandoverValidator : AbstractValidator<StartHandover>
{
    public StartHandoverValidator()
    {
        RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("Observațiile au cel mult 1000 de caractere.");
    }
}

internal sealed class GetWarehouseKeepersHandler(IWarehouseStore warehouses, IWarehouseKeeperStore store, ICurrentContext context)
    : IQueryHandler<GetWarehouseKeepers, WarehouseKeepersDto>
{
    public async Task<WarehouseKeepersDto> Handle(GetWarehouseKeepers request, CancellationToken cancellationToken)
    {
        await WarehouseAccess.EnsureVisibleAsync(warehouses, context, request.WarehouseId, cancellationToken).ConfigureAwait(false);
        return await store.ListAsync(context.CompanyId, request.WarehouseId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveWarehouseKeeperHandler(IWarehouseStore warehouses, IWarehouseKeeperStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveWarehouseKeeper, InventorySaved>
{
    public async Task<InventorySaved> Handle(SaveWarehouseKeeper request, CancellationToken cancellationToken)
    {
        await WarehouseAccess.EnsureVisibleAsync(warehouses, context, request.WarehouseId, cancellationToken).ConfigureAwait(false);
        var record = new WarehouseKeeperRecord(request.Id, request.WarehouseId, request.EmployeeId, request.Role, request.ValidFrom, request.ValidTo,
            string.IsNullOrWhiteSpace(request.GuaranteeNote) ? null : request.GuaranteeNote.Trim(), request.RowVersion);
        var saved = await store.SaveKeeperAsync(context.CompanyId, record, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.Warehouse", request.WarehouseId, new
        {
            Keeper = saved.Id, record.EmployeeId, record.Role, record.ValidFrom, record.ValidTo, record.GuaranteeNote,
        });
        return saved;
    }
}

internal sealed class HandoverHandler(IWarehouseStore warehouses, IWarehouseKeeperStore store, IOutbox outbox, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<StartHandover, InventorySaved>, ICommandHandler<CompleteHandover, InventorySaved>,
    ICommandHandler<CancelHandover, InventorySaved>
{
    public async Task<InventorySaved> Handle(StartHandover request, CancellationToken cancellationToken)
    {
        await WarehouseAccess.EnsureVisibleAsync(warehouses, context, request.WarehouseId, cancellationToken).ConfigureAwait(false);
        var saved = await store.StartHandoverAsync(context.CompanyId, request.WarehouseId, request.HandoverDate, request.ToEmployeeId,
            string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(), context.UserId, cancellationToken).ConfigureAwait(false);
        await WarehouseEvents.PublishAsync(warehouses, outbox, context.CompanyId, request.WarehouseId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.Warehouse", request.WarehouseId, new { Handover = saved.Id, request.HandoverDate, request.ToEmployeeId });
        return saved;
    }

    public async Task<InventorySaved> Handle(CompleteHandover request, CancellationToken cancellationToken)
    {
        var done = await store.CompleteHandoverAsync(context.CompanyId, request.Id, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        await outbox.EnqueueAsync(new GestionarSchimbat(done.WarehouseId, done.FromEmployeeId, done.ToEmployeeId, done.HandoverDate, done.InventoryCountId)
        {
            CompanyId = context.CompanyId,
        }, cancellationToken).ConfigureAwait(false);
        await WarehouseEvents.PublishAsync(warehouses, outbox, context.CompanyId, done.WarehouseId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.Warehouse", done.WarehouseId, new { Handover = done.Id, Completed = true, done.FromEmployeeId, done.ToEmployeeId });
        return new InventorySaved(done.Id, done.RowVersion);
    }

    public async Task<InventorySaved> Handle(CancelHandover request, CancellationToken cancellationToken)
    {
        var saved = await store.CancelHandoverAsync(context.CompanyId, request.Id, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Inv.WarehouseHandover", saved.Id, new { Cancelled = true });
        return saved;
    }
}

internal sealed class NotifyLeavingKeepersHandler(IWarehouseKeeperStore store, INotificationService notifications, ICurrentContext context)
    : ICommandHandler<NotifyLeavingKeepers, int>
{
    public const int WarningDays = 10;
    public const string AccountantRole = "CONTABIL_STOCURI";

    public async Task<int> Handle(NotifyLeavingKeepers request, CancellationToken cancellationToken)
    {
        var created = 0;
        foreach (var keeper in await store.ListLeavingAsync(context.CompanyId, request.Today, WarningDays, cancellationToken).ConfigureAwait(false))
        {
            // Doua praguri: cu 10 zile inainte (sau prima zi in care jobul il vede) si in ziua plecarii.
            var today = keeper.LeaveDate == request.Today;
            var title = today ? $"Gestionarul {keeper.EmployeeName} pleacă astăzi" : $"Gestionarul {keeper.EmployeeName} pleacă la {keeper.LeaveDate:dd.MM.yyyy}";
            var body = $"Gestiunea {keeper.WarehouseCode} rămâne fără {(keeper.Role == 1 ? "gestionar titular" : "înlocuitor")}. Pregătiți predarea gestiunii.";
            created += await notifications.NotifyRoleAsync(context.CompanyId, AccountantRole, new NotificationDto("Inv.KeeperLeaving", title, body, "/stocuri/gestiuni",
                "Warehouse", keeper.WarehouseId, $"keeper-leaving:{keeper.WarehouseId}:{keeper.EmployeeId}:{keeper.LeaveDate:yyyyMMdd}:{(today ? 0 : WarningDays)}"),
                cancellationToken).ConfigureAwait(false);
        }

        return created;
    }
}
