using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Consignment;
using Erp.Sales.Application.DeliveryPlans;
using Erp.Sales.Application.ETransport;
using Erp.Sales.Contracts;
using Erp.Sales.Infrastructure.Customers;

namespace Erp.Sales.Infrastructure.DeliveryOrders;

/// <summary>Regulile si declaratiile e-Transport prin sales.usp_ETransport* (V4 3.7).</summary>
public sealed class ETransportStore(IDbSession session) : IETransportStore
{
    public async Task<IReadOnlyList<ETransportRuleDto>> ListRulesAsync(int companyId, DateOnly? onDate, bool activeOnly, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<RuleRow>(Command("sales.usp_ETransportRule_List",
            new { CompanyId = companyId, OnDate = onDate?.ToDateTime(TimeOnly.MinValue), ActiveOnly = activeOnly }, ct)).ConfigureAwait(false))
            .Select(r => new ETransportRuleDto(r.Id, r.CompanyId, r.Code, r.Name, r.Scope, r.CnCodePrefixes, r.MinGrossWeightKg, r.MinValueRon, r.ThresholdBasis,
                DateOnly.FromDateTime(r.ValidFrom), Dates.Of(r.ValidTo), r.IsActive, r.IsSystem, r.RowVersion))];

    public Task<SalesSaved> SaveRuleAsync(int companyId, SaveETransportRule rule, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_ETransportRule_Save", new
        {
            CompanyId = companyId, rule.Id, Code = rule.Code.Trim(), Name = rule.Name.Trim(), rule.Scope,
            CnCodePrefixes = string.IsNullOrWhiteSpace(rule.CnCodePrefixes) ? null : rule.CnCodePrefixes.Trim(), rule.MinGrossWeightKg, rule.MinValueRon,
            rule.ThresholdBasis, ValidFrom = rule.ValidFrom.ToDateTime(TimeOnly.MinValue), ValidTo = rule.ValidTo?.ToDateTime(TimeOnly.MinValue), rule.IsActive,
            rule.RowVersion, UserId = userId,
        }, ct));
    }

    public async Task<byte> UpsertAsync(int companyId, ETransportUpsert upsert, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(upsert);
        var row = await session.Connection.QuerySingleAsync<UpsertRow>(Command("sales.usp_ETransport_Upsert", new
        {
            CompanyId = companyId, upsert.DeliveryNoteId, upsert.Status, upsert.RuleId, upsert.OperationTypeCode, upsert.PurposeCode, upsert.RequestId,
            upsert.VehicleNo, upsert.TrailerNo, TransportDate = upsert.TransportDate?.ToDateTime(TimeOnly.MinValue), upsert.GrossWeightKg, upsert.ValueRon,
            UserId = userId,
        }, ct)).ConfigureAwait(false);
        return row.ETransportStatus;
    }

    public async Task<ETransportResponseRow?> SaveResponseAsync(ETransportRaspuns response, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(response);
        var row = await session.Connection.QuerySingleOrDefaultAsync<ResponseRow>(Command("sales.usp_ETransport_SaveResponse", new
        {
            response.RequestId, response.Uit, UitValidUntil = response.UitValidUntil?.ToDateTime(TimeOnly.MinValue), response.Errors,
        }, ct)).ConfigureAwait(false);
        return row is null ? null : new ETransportResponseRow(row.Id, row.CompanyId, row.DeliveryNoteId, row.Status, row.Uit, Dates.Of(row.UitValidUntil), row.Errors);
    }

    public async Task<IReadOnlyList<ETransportDeclarationRow>> ListAsync(int companyId, long deliveryNoteId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<DeclarationRow>(Command("sales.usp_ETransport_List",
            new { CompanyId = companyId, DeliveryNoteId = deliveryNoteId }, ct)).ConfigureAwait(false))
            .Select(r => new ETransportDeclarationRow(r.Id, r.Seq, r.RuleId, r.RuleCode, r.OperationTypeCode.Trim(), r.OperationTypeName, r.PurposeCode.Trim(),
                r.PurposeName, r.Status, r.RequestId, r.Uit, Dates.Of(r.UitValidUntil), r.Errors, r.VehicleNo, r.TrailerNo, DateOnly.FromDateTime(r.TransportDate),
                r.GrossWeightKg, r.ValueRon, r.SubmittedAt, r.RespondedAt))];

    public async Task<ETransportNoteData?> GetDataAsync(int companyId, long deliveryNoteId, int? loadingLocationId, int? consignmentLocationId,
        CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_ETransport_Data", new
        {
            CompanyId = companyId, DeliveryNoteId = deliveryNoteId, LoadingLocationId = loadingLocationId, ConsignmentLocationId = consignmentLocationId,
        }, ct)).ConfigureAwait(false);
        var h = (await grid.ReadAsync<DataRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<DataLineRow>().ConfigureAwait(false))
            .Select(l => new ETransportLineDto(l.CnCode.Trim(), l.Name, l.Qty, l.UneceCode.Trim(), l.NetWeightKg, l.GrossWeightKg, l.ValueRon)).ToList();
        var loading = h.LoadingCountryCode is null ? null : new ETransportPlaceDto(h.LoadingCountryCode.Trim(), h.LoadingCountyCode, h.LoadingCity, h.LoadingStreet);
        var carrier = h.CarrierName is null ? null : new ETransportPartyDto(h.CarrierTaxId, h.CarrierName, h.CarrierCountryCode?.Trim() ?? "RO");
        return new ETransportNoteData(new ETransportPartyDto(h.PartnerTaxId, h.PartnerName, h.PartnerCountryCode.Trim()), loading,
            new ETransportPlaceDto(h.UnloadingCountryCode.Trim(), h.UnloadingCountyCode, h.UnloadingCity, h.UnloadingStreet), carrier, h.DestinationIsEu, lines);
    }

    public async Task<IReadOnlyList<ETransportGoods>> GetPlanGoodsAsync(int companyId, long deliveryPlanId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<GoodsRow>(Command("sales.usp_ETransport_PlanGoods",
            new { CompanyId = companyId, DeliveryPlanId = deliveryPlanId }, ct)).ConfigureAwait(false))
            .Select(r => new ETransportGoods(r.DeliveryNoteId, r.CnCode?.Trim(), r.GrossWeightKg, r.ValueRon))];

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record RuleRow(int Id, int? CompanyId, string Code, string Name, byte Scope, string? CnCodePrefixes, decimal MinGrossWeightKg,
        decimal MinValueRon, byte ThresholdBasis, DateTime ValidFrom, DateTime? ValidTo, bool IsActive, bool IsSystem, byte[] RowVersion);

    private sealed record UpsertRow(long? Id, byte ETransportStatus);

    private sealed record ResponseRow(long Id, int CompanyId, long DeliveryNoteId, byte Status, string? Uit, DateTime? UitValidUntil, string? Errors);

    private sealed record DeclarationRow(long Id, short Seq, int? RuleId, string? RuleCode, string OperationTypeCode, string OperationTypeName,
        string PurposeCode, string PurposeName, byte Status, Guid? RequestId, string? Uit, DateTime? UitValidUntil, string? Errors, string? VehicleNo,
        string? TrailerNo, DateTime TransportDate, decimal GrossWeightKg, decimal ValueRon, DateTime? SubmittedAt, DateTime? RespondedAt);

    private sealed record DataRow(string? PartnerTaxId, string PartnerName, string PartnerCountryCode, string? LoadingCountryCode, string? LoadingCountyCode,
        string? LoadingCity, string? LoadingStreet, string UnloadingCountryCode, string? UnloadingCountyCode, string? UnloadingCity, string? UnloadingStreet,
        string? CarrierTaxId, string? CarrierName, string? CarrierCountryCode, bool DestinationIsEu);

    private sealed record DataLineRow(string CnCode, string Name, decimal Qty, string UneceCode, decimal NetWeightKg, decimal GrossWeightKg, decimal ValueRon);

    private sealed record GoodsRow(long DeliveryNoteId, string? CnCode, decimal GrossWeightKg, decimal ValueRon);
}

/// <summary>Raspunsul ANAF la declaratia e-Transport (ETransportRaspuns, Integrari 02.14): UIT-ul si valabilitatea sau erorile, idempotent pe cerere.</summary>
public sealed class SaveETransportResponse(IDbSession session, IETransportStore store) : IIntegrationEventHandler<ETransportRaspuns>
{
    public Task HandleAsync(ETransportRaspuns evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return store.SaveResponseAsync(evt, ct);
    }
}

/// <summary>Vehiculele si planurile de livrare prin sales.usp_Vehicle_* si sales.usp_DeliveryPlan_* (V4 3.4).</summary>
public sealed class DeliveryPlanStore(IDbSession session) : IDeliveryPlanStore
{
    public async Task<IReadOnlyList<VehicleDto>> ListVehiclesAsync(int companyId, string? search, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<VehicleDto>(Command("sales.usp_Vehicle_List", new { CompanyId = companyId, Search = search }, ct))
            .ConfigureAwait(false)];

    public Task<SalesSaved> SaveVehicleAsync(int companyId, SaveVehicle vehicle, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_Vehicle_Save", new
        {
            CompanyId = companyId, vehicle.Id, vehicle.PlateNo, vehicle.Name, vehicle.CapacityKg, vehicle.CapacityM3, vehicle.DefaultTrailerNo,
            vehicle.StrictCapacity, vehicle.IsActive, vehicle.RowVersion, UserId = userId,
        }, ct));
    }

    public async Task<IReadOnlyList<DeliveryPlanRow>> ListAsync(int companyId, GetDeliveryPlans query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return [.. (await session.Connection.QueryAsync<PlanRow>(Command("sales.usp_DeliveryPlan_List", new
        {
            CompanyId = companyId, FromDate = query.FromDate?.ToDateTime(TimeOnly.MinValue), ToDate = query.ToDate?.ToDateTime(TimeOnly.MinValue),
            query.WarehouseId, Status = (byte?)query.Status,
        }, ct)).ConfigureAwait(false)).Select(r => new DeliveryPlanRow(r.Id, r.Number, DateOnly.FromDateTime(r.PlanDate), r.WarehouseId, r.VehicleId, r.PlateNo,
            r.CapacityKg, r.DriverName, (DeliveryPlanStatus)r.Status, r.TotalGrossWeightKg, r.TotalValueRon, r.StopCount, r.NoteCount))];
    }

    public async Task<DeliveryPlanDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_DeliveryPlan_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var header = new DeliveryPlanHeaderDto(h.Id, h.Number, DateOnly.FromDateTime(h.PlanDate), h.WarehouseId, h.VehicleId, h.PlateNo, h.CapacityKg,
            h.StrictCapacity, h.DriverUserId, h.DriverName, h.CarrierPartnerId, h.TrailerNo, (DeliveryPlanStatus)h.Status, h.TotalGrossWeightKg, h.TotalValueRon,
            h.Note, h.DispatchedAt, h.CompletedAt, h.RowVersion);
        var stops = (await grid.ReadAsync<DeliveryPlanStopDto>().ConfigureAwait(false)).ToList();
        var notes = (await grid.ReadAsync<NoteRow>().ConfigureAwait(false)).Select(n => new DeliveryPlanNoteDto(n.Id, n.Number, n.DeliveryPlanStopId, n.PartnerId,
            (SalesDeliveryNoteStatus)n.Status, n.GrossWeightKg, n.TotalAmountRon, n.ETransportStatus, n.Uit, Dates.Of(n.UitValidUntil), n.VehicleNo)).ToList();
        var orders = (await grid.ReadAsync<OrderRow>().ConfigureAwait(false))
            .Select(o => new DeliveryPlanOrderDto(o.Id, o.Number, (DeliveryOrderStatus)o.Status, o.GrossWeightKg)).ToList();
        return new DeliveryPlanDetail(header, stops, notes, orders);
    }

    public async Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, DeliveryPlanSave save, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(save);
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_DeliveryPlan_Save", new
        {
            CompanyId = companyId, save.Id, save.Number, PlanDate = save.PlanDate.ToDateTime(TimeOnly.MinValue), save.WarehouseId, save.VehicleId,
            save.DriverUserId, save.DriverName, save.CarrierPartnerId, save.TrailerNo, save.Note, NoteIds = JsonSerializer.Serialize(save.NoteIds),
            DeliveryOrderIds = JsonSerializer.Serialize(save.DeliveryOrderIds), save.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return (row.Id, row.RowVersion);
    }

    public Task<byte[]> SetStatusAsync(int companyId, long id, IReadOnlyCollection<DeliveryPlanStatus> from, DeliveryPlanStatus to, byte[] rowVersion, int userId,
        CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_DeliveryPlan_SetStatus", new
        {
            CompanyId = companyId, Id = id, From = JsonSerializer.Serialize(from.Select(s => (byte)s)), To = (byte)to, RowVersion = rowVersion, UserId = userId,
        }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record PlanRow(long Id, string Number, DateTime PlanDate, int WarehouseId, int? VehicleId, string? PlateNo, decimal? CapacityKg,
        string? DriverName, byte Status, decimal TotalGrossWeightKg, decimal TotalValueRon, int StopCount, int NoteCount);

    private sealed record HeaderRow(long Id, string Number, DateTime PlanDate, int WarehouseId, int? VehicleId, string? PlateNo, decimal? CapacityKg,
        bool? StrictCapacity, int? DriverUserId, string? DriverName, int? CarrierPartnerId, string? TrailerNo, byte Status, decimal TotalGrossWeightKg,
        decimal TotalValueRon, string? Note, DateTime? DispatchedAt, DateTime? CompletedAt, byte[] RowVersion);

    private sealed record NoteRow(long Id, string? Number, long? DeliveryPlanStopId, int PartnerId, byte Status, decimal GrossWeightKg, decimal TotalAmountRon,
        byte ETransportStatus, string? Uit, DateTime? UitValidUntil, string? VehicleNo);

    private sealed record OrderRow(long Id, string Number, byte Status, decimal GrossWeightKg);
}

/// <summary>Rapoartele de consum ale consignatiei prin sales.usp_ConsignmentReport_* (V4 3.10).</summary>
public sealed class ConsignmentStore(IDbSession session) : IConsignmentStore
{
    public async Task<IReadOnlyList<ConsignmentReportRow>> ListAsync(int companyId, int? partnerId, ConsignmentReportStatus? status, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("sales.usp_ConsignmentReport_List",
            new { CompanyId = companyId, PartnerId = partnerId, Status = (byte?)status }, ct)).ConfigureAwait(false))
            .Select(r => new ConsignmentReportRow(r.Id, r.Number, DateOnly.FromDateTime(r.DocDate), r.PartnerId, r.PartnerName, r.ConsignmentWarehouseId,
                DateOnly.FromDateTime(r.PeriodFrom), DateOnly.FromDateTime(r.PeriodTo), (ConsignmentReportStatus)r.Status, r.Source, r.LineCount, r.TotalQtyBase))];

    public async Task<ConsignmentReportDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_ConsignmentReport_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = (await grid.ReadAsync<HeaderRow>().ConfigureAwait(false)).SingleOrDefault();
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<ConsignmentReportLineDto>().ConfigureAwait(false)).ToList();
        return new ConsignmentReportDetail(new ConsignmentReportHeaderDto(h.Id, h.Number, DateOnly.FromDateTime(h.DocDate), h.PartnerId, h.PartnerName,
            h.ConsignmentWarehouseId, DateOnly.FromDateTime(h.PeriodFrom), DateOnly.FromDateTime(h.PeriodTo), (ConsignmentReportStatus)h.Status, h.Source, h.Note,
            h.ValidatedAt, h.CreatedAt, h.RowVersion), lines);
    }

    public async Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, SaveConsignmentReport report, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(report);
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("sales.usp_ConsignmentReport_Save", new
        {
            CompanyId = companyId, report.Id, DocDate = report.DocDate.ToDateTime(TimeOnly.MinValue), report.PartnerId, report.ConsignmentWarehouseId,
            PeriodFrom = report.PeriodFrom.ToDateTime(TimeOnly.MinValue), PeriodTo = report.PeriodTo.ToDateTime(TimeOnly.MinValue), report.Source, report.Note,
            Lines = JsonSerializer.Serialize(report.Lines), report.RowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return (row.Id, row.RowVersion);
    }

    public Task<byte[]> ValidateAsync(int companyId, long id, string number, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("sales.usp_ConsignmentReport_Validate",
            new { CompanyId = companyId, Id = id, Number = number, RowVersion = rowVersion, UserId = userId }, ct));

    public Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_ConsignmentReport_Delete", new { CompanyId = companyId, Id = id, RowVersion = rowVersion }, ct));

    public async Task<IReadOnlyList<ConsignmentVariantRow>> VariantsAsync(int companyId, int warehouseId, IReadOnlyCollection<int>? variantIds,
        CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<ConsignmentVariantRow>(Command("sales.usp_Consignment_Variants", new
        {
            CompanyId = companyId, WarehouseId = warehouseId, Variants = variantIds is null ? null : JsonSerializer.Serialize(variantIds),
        }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyDictionary<int, decimal>> PendingAsync(int companyId, int warehouseId, long? excludeId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<PendingRow>(Command("sales.usp_ConsignmentReport_Pending",
            new { CompanyId = companyId, WarehouseId = warehouseId, ExcludeId = excludeId }, ct)).ConfigureAwait(false))
            .ToDictionary(r => r.ItemVariantId, r => r.QtyBase);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record PendingRow(int ItemVariantId, decimal QtyBase);

    private sealed record ListRow(long Id, string? Number, DateTime DocDate, int PartnerId, string PartnerName, int ConsignmentWarehouseId, DateTime PeriodFrom,
        DateTime PeriodTo, byte Status, byte Source, int LineCount, decimal TotalQtyBase);

    private sealed record HeaderRow(long Id, string? Number, DateTime DocDate, int PartnerId, string PartnerName, int ConsignmentWarehouseId, DateTime PeriodFrom,
        DateTime PeriodTo, byte Status, byte Source, string? Note, DateTime? ValidatedAt, DateTime CreatedAt, byte[] RowVersion);
}
