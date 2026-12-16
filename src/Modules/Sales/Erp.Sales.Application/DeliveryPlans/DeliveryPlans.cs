using Erp.Core.Contracts;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.ETransport;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.DeliveryPlans;

// Vanzari V4.2 (02.03, V4 3.4, decizia 7): vehiculele firmei si planul de livrare al zilei (avizele pe opriri, masa si valoarea incarcaturii, capacitatea),
// incarcarea cu e-Transport pe incarcatura vehiculului, plecarea si incheierea. Planul nu optimizeaza rute (TMS, 02.07).

public sealed record VehicleDto(int Id, string PlateNo, string? Name, decimal? CapacityKg, decimal? CapacityM3, string? DefaultTrailerNo, bool StrictCapacity,
    bool IsActive, byte[] RowVersion);

public enum DeliveryPlanStatus : byte
{
    Planned = 1,
    Loaded = 3,
    Completed = 4,
    Dispatched = 6,
}

public sealed record DeliveryPlanRow(long Id, string Number, DateOnly PlanDate, int WarehouseId, int? VehicleId, string? PlateNo, decimal? CapacityKg,
    string? DriverName, DeliveryPlanStatus Status, decimal TotalGrossWeightKg, decimal TotalValueRon, int StopCount, int NoteCount)
{
    public decimal? LoadPct => DeliveryLoad.Pct(TotalGrossWeightKg, CapacityKg);
}

public sealed record DeliveryPlanHeaderDto(long Id, string Number, DateOnly PlanDate, int WarehouseId, int? VehicleId, string? PlateNo, decimal? CapacityKg,
    bool? StrictCapacity, int? DriverUserId, string? DriverName, int? CarrierPartnerId, string? TrailerNo, DeliveryPlanStatus Status, decimal TotalGrossWeightKg,
    decimal TotalValueRon, string? Note, DateTime? DispatchedAt, DateTime? CompletedAt, byte[] RowVersion)
{
    public bool OverCapacity => CapacityKg is { } capacity && TotalGrossWeightKg > capacity;

    public decimal? LoadPct => DeliveryLoad.Pct(TotalGrossWeightKg, CapacityKg);
}

/// <summary>Incarcatura planului fata de capacitatea vehiculului, in procente intregi; null fara capacitate.</summary>
internal static class DeliveryLoad
{
    public static decimal? Pct(decimal weightKg, decimal? capacityKg) =>
        capacityKg is { } capacity && capacity > 0m ? decimal.Round(weightKg / capacity * 100m, 0, MidpointRounding.AwayFromZero) : null;
}

public sealed record DeliveryPlanStopDto(long Id, short Seq, int PartnerId, string PartnerName, int? DeliveryPointId, DateTime? ArrivedAt, DateTime? DeliveredAt);

public sealed record DeliveryPlanNoteDto(long Id, string? Number, long? DeliveryPlanStopId, int PartnerId, SalesDeliveryNoteStatus Status, decimal GrossWeightKg,
    decimal TotalAmountRon, byte ETransportStatus, string? Uit, DateOnly? UitValidUntil, string? VehicleNo);

public sealed record DeliveryPlanOrderDto(long Id, string Number, DeliveryOrderStatus Status, decimal GrossWeightKg);

public sealed record DeliveryPlanDetail(DeliveryPlanHeaderDto Header, IReadOnlyList<DeliveryPlanStopDto> Stops, IReadOnlyList<DeliveryPlanNoteDto> Notes,
    IReadOnlyList<DeliveryPlanOrderDto> DeliveryOrders);

public sealed record DeliveryPlanSave(long? Id, string? Number, DateOnly PlanDate, int WarehouseId, int? VehicleId, int? DriverUserId, string? DriverName,
    int? CarrierPartnerId, string? TrailerNo, string? Note, IReadOnlyList<long> NoteIds, IReadOnlyList<long> DeliveryOrderIds, byte[]? RowVersion);

public interface IDeliveryPlanStore
{
    Task<IReadOnlyList<VehicleDto>> ListVehiclesAsync(int companyId, string? search, CancellationToken ct);

    Task<SalesSaved> SaveVehicleAsync(int companyId, SaveVehicle vehicle, int userId, CancellationToken ct);

    Task<IReadOnlyList<DeliveryPlanRow>> ListAsync(int companyId, GetDeliveryPlans query, CancellationToken ct);

    Task<DeliveryPlanDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, DeliveryPlanSave save, int userId, CancellationToken ct);

    Task<byte[]> SetStatusAsync(int companyId, long id, IReadOnlyCollection<DeliveryPlanStatus> from, DeliveryPlanStatus to, byte[] rowVersion, int userId,
        CancellationToken ct);
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetVehicles(string? Search = null) : IQuery<IReadOnlyList<VehicleDto>>;

/// <summary>Vehiculul firmei; numarul de inmatriculare e unic indiferent de spatii, cratime si litere mici (52021, V4-A13).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryPlanManage)]
[Audited("Sales.Vehicle.Save")]
public sealed record SaveVehicle(int? Id, string PlateNo, string? Name, decimal? CapacityKg, decimal? CapacityM3, string? DefaultTrailerNo, bool StrictCapacity,
    bool IsActive, byte[]? RowVersion) : ICommand<SalesSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetDeliveryPlans(DateOnly? FromDate = null, DateOnly? ToDate = null, int? WarehouseId = null, DeliveryPlanStatus? Status = null)
    : IQuery<IReadOnlyList<DeliveryPlanRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetDeliveryPlan(long Id) : IQuery<DeliveryPlanDetail>;

/// <summary>
/// Planul zilei (V4 3.4): vehiculul (un plan neincheiat pe zi, 52365) sau transportatorul, soferul, avizele validate ale gestiunii in ordinea opririlor si
/// dispozitiile. Peste capacitatea vehiculului: avertizare (52366), blocare doar cu StrictCapacity.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryPlanManage)]
[Audited("Sales.DeliveryPlan.Save")]
public sealed record SaveDeliveryPlan(long? Id, DateOnly PlanDate, int WarehouseId, int? VehicleId, int? DriverUserId, string? DriverName,
    int? CarrierPartnerId, string? TrailerNo, string? Note, IReadOnlyList<long> NoteIds, IReadOnlyList<long>? DeliveryOrderIds, byte[]? RowVersion)
    : ICommand<SalesDocumentSaved>;

/// <summary>Incarcarea (Planificat -> Incarcat): e-Transport pe incarcatura vehiculului; declaratiile necesare se trimit daca integrarea e instalata.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryPlanManage)]
[Audited("Sales.DeliveryPlan.Load")]
public sealed record LoadDeliveryPlan(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>
/// Plecarea planului (-> Plecat): toate avizele trec in Plecat cu vehiculul si soferul planului; un aviz fara UIT necesar opreste plecarea (52356), un UIT
/// expirat cere declaratie noua (52357); peste capacitate cu StrictCapacity, 52366. PlanLivrarePlecat.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryPlanManage)]
[Audited("Sales.DeliveryPlan.Dispatch")]
public sealed record DispatchDeliveryPlan(long Id, byte[] RowVersion, DateTime? DispatchAt = null) : ICommand<SalesDocumentSaved>;

/// <summary>Incheierea planului plecat (-> Incheiat).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryPlanManage)]
[Audited("Sales.DeliveryPlan.Complete")]
public sealed record CompleteDeliveryPlan(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

public sealed class SaveVehicleValidator : AbstractValidator<SaveVehicle>
{
    public SaveVehicleValidator()
    {
        RuleFor(x => x.PlateNo).NotEmpty().MaximumLength(15);
        RuleFor(x => x.Name).MaximumLength(100);
        RuleFor(x => x.DefaultTrailerNo).MaximumLength(15);
        RuleFor(x => x.CapacityKg).GreaterThan(0m).When(x => x.CapacityKg is not null);
        RuleFor(x => x.CapacityM3).GreaterThan(0m).When(x => x.CapacityM3 is not null);
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

public sealed class SaveDeliveryPlanValidator : AbstractValidator<SaveDeliveryPlan>
{
    public SaveDeliveryPlanValidator()
    {
        RuleFor(x => x.WarehouseId).GreaterThan(0);
        RuleFor(x => x.NoteIds).NotNull();
        RuleFor(x => x.NoteIds).Must(n => n.Distinct().Count() == n.Count).WithMessage("Un aviz apare o singură dată în plan.");
        RuleFor(x => x.DriverName).MaximumLength(100);
        RuleFor(x => x.TrailerNo).MaximumLength(15);
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal static class DeliveryPlanErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Planul de livrare nu există în firmă.");

    /// <summary>Incarcatura peste capacitate: avertizarea intoarsa sau, cu StrictCapacity, eroarea 52366.</summary>
    public static string? Capacity(DeliveryPlanHeaderDto plan)
    {
        if (!plan.OverCapacity)
        {
            return null;
        }

        var message = $"Încărcătura ({plan.TotalGrossWeightKg:0.##} kg) depășește capacitatea vehiculului {plan.PlateNo} ({plan.CapacityKg:0.##} kg).";
        return plan.StrictCapacity == true ? throw new ErpException(ErpErrorKind.Conflict, "SALES_PLAN_OVER_CAPACITY", message) : message;
    }
}

internal sealed class GetVehiclesHandler(IDeliveryPlanStore store, ICurrentContext context) : IQueryHandler<GetVehicles, IReadOnlyList<VehicleDto>>
{
    public Task<IReadOnlyList<VehicleDto>> Handle(GetVehicles request, CancellationToken cancellationToken) =>
        store.ListVehiclesAsync(context.CompanyId, string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(), cancellationToken);
}

internal sealed class SaveVehicleHandler(IDeliveryPlanStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveVehicle, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveVehicle request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveVehicleAsync(context.CompanyId, request with { PlateNo = request.PlateNo.Trim() }, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.Vehicle", saved.Id, request with { RowVersion = null });
        return saved;
    }
}

internal sealed class GetDeliveryPlansHandler(IDeliveryPlanStore store, ICurrentContext context) : IQueryHandler<GetDeliveryPlans, IReadOnlyList<DeliveryPlanRow>>
{
    public Task<IReadOnlyList<DeliveryPlanRow>> Handle(GetDeliveryPlans request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request, cancellationToken);
}

internal sealed class GetDeliveryPlanHandler(IDeliveryPlanStore store, ICurrentContext context) : IQueryHandler<GetDeliveryPlan, DeliveryPlanDetail>
{
    public async Task<DeliveryPlanDetail> Handle(GetDeliveryPlan request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryPlanErrors.NotFound();
}

internal sealed class SaveDeliveryPlanHandler(IDeliveryPlanStore store, INumberSeriesService numbers, Erp.Inventory.Contracts.IWarehouseLookup warehouses, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveDeliveryPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveDeliveryPlan request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        if (request.Id is null)
        {
            // Gestiunea se alege numai la creare (modificarea planului nu o schimbă).
            await SalesWarehouses.EnsureAsync(warehouses, request.WarehouseId, companyId, "Gestiunea planului", cancellationToken).ConfigureAwait(false);
        }

        var number = request.Id is null
            ? (await numbers.NextAsync(companyId, SalesDocumentTypes.DeliveryPlan, request.PlanDate, cancellationToken,
                choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted
            : null;
        var (id, _) = await store.SaveAsync(companyId, new DeliveryPlanSave(request.Id, number, request.PlanDate, request.WarehouseId, request.VehicleId,
            request.DriverUserId, string.IsNullOrWhiteSpace(request.DriverName) ? null : request.DriverName.Trim(), request.CarrierPartnerId,
            string.IsNullOrWhiteSpace(request.TrailerNo) ? null : request.TrailerNo.Trim().ToUpperInvariant(),
            string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(), request.NoteIds, request.DeliveryOrderIds ?? [], request.RowVersion),
            context.UserId, cancellationToken).ConfigureAwait(false);
        var plan = await store.GetAsync(companyId, id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryPlanErrors.NotFound();
        var warning = DeliveryPlanErrors.Capacity(plan.Header);
        audit.Describe("Sales.DeliveryPlan", id, new { plan.Header.Number, request.VehicleId, Notes = request.NoteIds.Count, plan.Header.TotalGrossWeightKg });
        return new SalesDocumentSaved(id, plan.Header.RowVersion, warning is null ? [] : [warning]);
    }
}

/// <summary>Evaluarea e-Transport a avizelor planului pe incarcatura vehiculului (V4 3.7, V4-A6).</summary>
public sealed class DeliveryPlanETransport(IDeliveryNoteStore notes, IETransportStore store, ETransportService etransport, ICurrentContext context,
    TimeProvider time)
{
    public async Task<IReadOnlyList<SalesDeliveryNoteDetail>> EvaluateAsync(DeliveryPlanDetail plan, DateOnly transportDate, bool autoSubmit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var load = await store.GetPlanGoodsAsync(context.CompanyId, plan.Header.Id, ct).ConfigureAwait(false);
        var today = SalesDays.Today(time);
        var result = new List<SalesDeliveryNoteDetail>();
        foreach (var n in plan.Notes.Where(n => n.Status == SalesDeliveryNoteStatus.Validated))
        {
            var note = await notes.GetAsync(context.CompanyId, n.Id, 0, today, ct).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
            await etransport.EvaluateAsync(note, transportDate, load, autoSubmit, ct).ConfigureAwait(false);
            result.Add(await notes.GetAsync(context.CompanyId, n.Id, 0, today, ct).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound());
        }

        return result;
    }
}

internal sealed class LoadDeliveryPlanHandler(IDeliveryPlanStore store, DeliveryPlanETransport etransport, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<LoadDeliveryPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(LoadDeliveryPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryPlanErrors.NotFound();
        var warnings = new List<string>();
        if (DeliveryPlanErrors.Capacity(plan.Header) is { } capacity)
        {
            warnings.Add(capacity);
        }

        var rowVersion = await store.SetStatusAsync(context.CompanyId, request.Id, [DeliveryPlanStatus.Planned], DeliveryPlanStatus.Loaded, request.RowVersion,
            context.UserId, cancellationToken).ConfigureAwait(false);
        var notes = await etransport.EvaluateAsync(plan, plan.Header.PlanDate, true, cancellationToken).ConfigureAwait(false);
        warnings.AddRange(notes.Where(n => n.Header.ETransportStatus is ETransportService.Needed or ETransportService.Rejected)
            .Select(n => $"Avizul {n.Header.Number} cere cod UIT e-Transport înainte de plecare."));
        audit.Describe("Sales.DeliveryPlan", request.Id, new { Loaded = true });
        return new SalesDocumentSaved(request.Id, rowVersion, warnings);
    }
}

internal sealed class DispatchDeliveryPlanHandler(IDeliveryPlanStore store, IDeliveryNoteStore notes, DeliveryPlanETransport planETransport,
    ETransportService etransport, IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<DispatchDeliveryPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(DispatchDeliveryPlan request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var plan = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw DeliveryPlanErrors.NotFound();
        var h = plan.Header;
        if (plan.Notes.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_DO_LOCKED", "Planul nu are avize de livrat.");
        }

        var warnings = new List<string>();
        if (DeliveryPlanErrors.Capacity(h) is { } capacity)
        {
            warnings.Add(capacity);
        }

        var at = request.DispatchAt ?? time.GetUtcNow().UtcDateTime;
        var day = DateOnly.FromDateTime(at);
        var evaluated = await planETransport.EvaluateAsync(plan, day, true, cancellationToken).ConfigureAwait(false);
        foreach (var note in evaluated)
        {
            if (await etransport.EnsureDispatchableAsync(note.Header, day, cancellationToken).ConfigureAwait(false) is { } warning)
            {
                warnings.Add(warning);
            }
        }

        var rowVersion = await store.SetStatusAsync(companyId, request.Id, [DeliveryPlanStatus.Planned, DeliveryPlanStatus.Loaded], DeliveryPlanStatus.Dispatched,
            request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        var ids = plan.Notes.Where(n => n.Status == SalesDeliveryNoteStatus.Validated).Select(n => n.Id).ToList();
        if (ids.Count > 0)
        {
            await notes.DispatchAsync(companyId, ids, h.PlateNo, h.TrailerNo, h.DriverName, at, context.UserId, cancellationToken).ConfigureAwait(false);
        }

        await outbox.EnqueueAsync(new PlanLivrarePlecat(h.Id, h.Number, h.PlateNo, [.. plan.Notes.Select(n => n.Id)])
        {
            CompanyId = companyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryPlan", request.Id, new { DispatchAt = at, Notes = ids.Count });
        return new SalesDocumentSaved(request.Id, rowVersion, warnings);
    }
}

internal sealed class CompleteDeliveryPlanHandler(IDeliveryPlanStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<CompleteDeliveryPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CompleteDeliveryPlan request, CancellationToken cancellationToken)
    {
        var rowVersion = await store.SetStatusAsync(context.CompanyId, request.Id, [DeliveryPlanStatus.Dispatched], DeliveryPlanStatus.Completed,
            request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryPlan", request.Id, new { Completed = true });
        return new SalesDocumentSaved(request.Id, rowVersion, []);
    }
}
