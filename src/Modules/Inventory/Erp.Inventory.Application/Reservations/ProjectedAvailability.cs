using Erp.Core.Contracts;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Reservations;

/// <summary>Calculul proiectatului (inv.usp_Availability_Projected): disponibilul de azi, zilele si fluxurile care le formeaza.</summary>
public sealed record ProjectedCalculation(decimal Available, IReadOnlyList<ProjectedAvailabilityDto> Days, IReadOnlyList<ProjectedFlow> Flows);

/// <summary>Accesul la date pentru proiectat si publicarea disponibilului (inv.usp_Availability_Projected, inv.usp_AvailabilityPublish_Scan).</summary>
public interface IAvailabilityStore
{
    Task<ProjectedCalculation> ProjectedAsync(int companyId, int warehouseId, int? depotId, int itemVariantId, DateOnly from, int days,
        IReadOnlyList<ProjectedFlow> external, CancellationToken ct);

    Task<IReadOnlyList<(int ItemVariantId, int WarehouseId, decimal Available)>> PublishScanAsync(int companyId, CancellationToken ct);

    Task<InventorySaved> SetPublishesAvailabilityAsync(int companyId, int warehouseId, bool publishes, byte[] rowVersion, int userId, CancellationToken ct);
}

/// <summary>
/// Disponibilul proiectat (02.05, S5 3.4): fluxurile interne (tranzit, cereri in asteptare, rezervari provizorii) in SQL si cele externe de la
/// modulele de deasupra Stocurilor (IProjectedFlowSource: comenzi la furnizor, comenzi de vanzare, productie).
/// </summary>
public sealed class ProjectedAvailabilityService(IAvailabilityStore store, IEnumerable<IProjectedFlowSource> sources)
{
    public const int MaxDays = 366;

    public async Task<ProjectedCalculation> CalculateAsync(int companyId, int warehouseId, int? depotId, int itemVariantId, DateOnly from, int days,
        CancellationToken ct)
    {
        days = Math.Clamp(days, 1, MaxDays);
        var external = new List<ProjectedFlow>();
        foreach (var source in sources)
        {
            external.AddRange(await source.GetFlowsAsync(companyId, warehouseId, depotId, itemVariantId, from, from.AddDays(days - 1), ct).ConfigureAwait(false));
        }

        return await store.ProjectedAsync(companyId, warehouseId, depotId, itemVariantId, from, days, external, ct).ConfigureAwait(false);
    }
}

/// <summary>O zi a proiectatului in ecran (macheta s5-04): cantitatile ca text si marcajul zilei critice (proiectat negativ).</summary>
public sealed record ProjectedDayDto(DateOnly Day, string Incoming, string Outgoing, string Projected, bool IsNegative);

public sealed record ProjectedFlowDto(DateOnly Day, ProjectedFlowKind Kind, string? Reference, string Incoming, string Outgoing, bool IsFlagged);

/// <summary>Disponibilul proiectat al unui SKU pe o gestiune (macheta s5-04): disponibilul de azi, zilele, fluxurile, prima zi negativa.</summary>
public sealed record ProjectedAvailabilityViewDto(int WarehouseId, int ItemVariantId, string AvailableToday, IReadOnlyList<ProjectedDayDto> Days,
    IReadOnlyList<ProjectedFlowDto> Flows, DateOnly? FirstNegativeDay);

[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.AvailabilityView)]
public sealed record GetProjectedAvailability(int WarehouseId, int ItemVariantId, int? DepotId = null, DateOnly? From = null, int Days = 30)
    : IQuery<ProjectedAvailabilityViewDto>;

/// <summary>Gestiunea publica disponibilul (S5 5.1): DisponibilModificat se trimite pentru SKU-urile ei.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.WarehouseManage)]
[Audited("Inv.Warehouse.PublishesAvailability")]
public sealed record SetWarehousePublishesAvailability(int Id, bool PublishesAvailability, byte[] RowVersion) : ICommand<InventorySaved>;

/// <summary>Jobul de 5 minute (S5 5.1) pe firma curenta: DisponibilModificat pentru SKU-urile al caror disponibil public s-a schimbat.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.SettingsManage)]
public sealed record PublishAvailabilityChanges : ICommand<int>;

internal sealed class GetProjectedAvailabilityValidator : AbstractValidator<GetProjectedAvailability>
{
    public GetProjectedAvailabilityValidator() =>
        RuleFor(x => x.Days).InclusiveBetween(1, ProjectedAvailabilityService.MaxDays).WithMessage("Orizontul este între 1 și 366 de zile.");
}

internal sealed class AvailabilityHandler(ProjectedAvailabilityService projected, IAvailabilityStore store, IWarehouseStore warehouses, IOutbox outbox,
    ICurrentContext context, TimeProvider time, IAuditScope audit)
    : IQueryHandler<GetProjectedAvailability, ProjectedAvailabilityViewDto>, ICommandHandler<SetWarehousePublishesAvailability, InventorySaved>,
    ICommandHandler<PublishAvailabilityChanges, int>
{
    public async Task<ProjectedAvailabilityViewDto> Handle(GetProjectedAvailability request, CancellationToken cancellationToken)
    {
        var warehouse = await warehouses.GetAsync(context.CompanyId, request.WarehouseId, cancellationToken).ConfigureAwait(false);
        if (warehouse is null || !ReservationAccess.CanSee(context, InventoryPermissions.AvailabilityView, warehouse.DimensionValueId))
        {
            throw ErpException.NotFound(InventoryErrorCodes.WarehouseNotFound, "Gestiunea nu există în firma curentă sau în gestiunile dumneavoastră.");
        }

        var result = await projected.CalculateAsync(context.CompanyId, request.WarehouseId, request.DepotId, request.ItemVariantId,
            request.From ?? BusinessDay.Today(time), request.Days, cancellationToken).ConfigureAwait(false);
        var days = result.Days.Select(d => new ProjectedDayDto(d.Day, Quantity.Format(d.Incoming), Quantity.Format(d.Outgoing), Quantity.Format(d.Projected),
            d.Projected < 0)).ToList();
        return new ProjectedAvailabilityViewDto(request.WarehouseId, request.ItemVariantId, Quantity.Format(result.Available), days,
            result.Flows.Select(f => new ProjectedFlowDto(f.Date, f.Kind, f.Reference, Quantity.Format(f.Incoming), Quantity.Format(f.Outgoing), f.IsFlagged))
                .ToList(),
            days.FirstOrDefault(d => d.IsNegative)?.Day);
    }

    public async Task<InventorySaved> Handle(SetWarehousePublishesAvailability request, CancellationToken cancellationToken)
    {
        var warehouse = await warehouses.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        if (warehouse is null || !ReservationAccess.CanSee(context, InventoryPermissions.WarehouseManage, warehouse.DimensionValueId))
        {
            throw ErpException.NotFound(InventoryErrorCodes.WarehouseNotFound, "Gestiunea nu există în firma curentă.");
        }

        var saved = await store.SetPublishesAvailabilityAsync(context.CompanyId, request.Id, request.PublishesAvailability, request.RowVersion, context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.Warehouse", request.Id, new { request.PublishesAvailability });
        return saved;
    }

    public async Task<int> Handle(PublishAvailabilityChanges request, CancellationToken cancellationToken)
    {
        var changes = await store.PublishScanAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var groups = changes.GroupBy(c => c.ItemVariantId).ToList();
        foreach (var variant in groups)
        {
            await outbox.EnqueueAsync(new DisponibilModificat(variant.Key, variant.Select(v => new WarehouseAvailability(v.WarehouseId, v.Available)).ToList())
            {
                CompanyId = context.CompanyId,
            }, cancellationToken).ConfigureAwait(false);
        }

        return groups.Count;
    }
}
