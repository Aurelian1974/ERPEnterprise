using System.Data;
using System.Globalization;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Documents;
using Erp.Inventory.Domain;

namespace Erp.Inventory.Infrastructure.Documents;

/// <summary>Documentele de stoc prin procedurile inv.usp_StockDocument_* (NET-06); cantitatile si valorile ies ca text (UI, bani).</summary>
public sealed class StockDocumentStore(IDbSession session) : IStockDocumentStore
{
    public async Task<IReadOnlyList<StockDocumentItemDto>> ListAsync(int companyId, string? documentType, byte? status, int? warehouseId, DateOnly? from,
        DateOnly? to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ItemRow>(session.Proc("inv.usp_StockDocument_List", new
        {
            CompanyId = companyId, DocumentType = documentType, Status = status, WarehouseId = warehouseId,
            DateFrom = from, DateTo = to,
        }, ct)).ConfigureAwait(false))
        .Select(r => new StockDocumentItemDto(r.Id, r.DocumentType, r.Number, r.DocumentDate, r.Status, r.ApprovalStatus, r.IsReversal,
            r.FromWarehouseId, r.FromWarehouseCode, r.ToWarehouseId, r.ToWarehouseCode, r.ReasonName, Money(r.TotalCost), r.LineCount)
        {
            Warehouses = new DocumentWarehouses(r.FromWarehouseDimensionId, r.ToWarehouseDimensionId),
        })
        .ToList();

    public async Task<StockDocumentDto?> GetAsync(int companyId, int id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("inv.usp_StockDocument_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var d = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (d is null)
        {
            return null;
        }

        var rows = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var lines = rows.Select(l => new StockDocumentLineDto(l.Id, l.LineNumber, l.ItemVariantId, l.VariantCode,
            l.ItemNameSnapshot, l.UomId, Quantity.Format(l.Qty), Quantity.Format(l.UomFactor), Quantity.Format(l.QtyBase), Quantity.Format(l.UnitCost),
            l.FromDepotId, l.FromWarehouseId, l.ToDepotId, l.ToWarehouseId, l.CostCenterId, l.ProjectId, Quantity.Format(l.ReceivedQtyBase),
            Quantity.Format(l.DifferenceQtyBase), l.DifferenceResolution, l.ReversedLineId, Quantity.Format(l.UnitCostPosted), Money(l.CostAmountPosted),
            l.ShipmentLineId, l.LotCode, l.ExpiryDate, l.ConfirmNewExpiry)
            {
                ToConstruction = l.ToConstruction, EmployeeId = l.EmployeeId, LocationId = l.LocationId, IsInventoryObject = l.IsInventoryObject,
                EmployeeName = l.EmployeeName, LocationName = l.LocationName,
            })
            .ToList();
        return new StockDocumentDto(d.Id, d.DocumentType, d.Number, d.DocumentDate, d.AccountingDate, d.FromDepotId,
            d.FromWarehouseId, d.FromWarehouseCode, d.ToDepotId, d.ToWarehouseId, d.ToWarehouseCode, d.ReasonId, d.ReasonCode, d.ReasonName,
            d.RequiresAttachment ?? false, d.PartnerId, d.CostCenterId, d.ProjectId, d.EmployeeId, d.TransferMode, d.TransitShipmentId, d.RelatedDocumentId,
            d.IsReversal, d.Status, d.ApprovalStatus, d.ApprovalNote, d.Notes, d.IsForcedNegative, Money(d.TotalCost), d.ValidatedAt, d.ReversedByDocumentId,
            d.CreatedBy, d.CreatedAt, d.ModifiedAt, lines, d.RowVersion)
        {
            Warehouses = new DocumentWarehouses(d.FromWarehouseDimensionId, d.ToWarehouseDimensionId)
            {
                LinesFrom = rows.Select(l => l.FromWarehouseDimensionId).OfType<int>().ToHashSet(),
                LinesTo = rows.Select(l => l.ToWarehouseDimensionId).OfType<int>().ToHashSet(),
            },
        };
    }

    public Task<InventorySaved> SaveAsync(StockDocumentRecord d, int userId, CancellationToken ct)
    {
        var lines = Tvp.Create(
            ("LineNumber", typeof(int)), ("ItemVariantId", typeof(int)), ("UomId", typeof(int)), ("Qty", typeof(decimal)), ("UomFactor", typeof(decimal)),
            ("UnitCost", typeof(decimal)), ("FromDepotId", typeof(int)), ("FromWarehouseId", typeof(int)), ("ToDepotId", typeof(int)),
            ("ToWarehouseId", typeof(int)), ("CostCenterId", typeof(int)), ("ProjectId", typeof(int)), ("NewLotCode", typeof(string)), ("ExpiryDate", typeof(DateTime)),
            ("ConfirmNewExpiry", typeof(bool)), ("EmployeeId", typeof(int)), ("LocationId", typeof(int)));
        foreach (var l in d.Lines)
        {
            lines.AddRow(l.LineNo, l.ItemVariantId, l.UomId, l.Qty, l.UomFactor, l.UnitCost, l.FromDepotId, l.FromWarehouseId, l.ToDepotId, l.ToWarehouseId,
                l.CostCenterId, l.ProjectId, l.LotCode, l.ExpiryDate, l.ConfirmNewExpiry, l.EmployeeId, l.LocationId);
        }

        return session.Connection.QuerySingleAsync<InventorySaved>(session.Proc("inv.usp_StockDocument_Save", new
        {
            d.Id, d.CompanyId, d.DocumentType, DocumentDate = d.DocumentDate,
            AccountingDate = d.AccountingDate, d.FromDepotId, d.FromWarehouseId, d.ToDepotId, d.ToWarehouseId, d.ReasonId,
            d.PartnerId, d.CostCenterId, d.ProjectId, d.EmployeeId, d.Notes, Lines = lines.AsTableValuedParameter("inv.tt_StockDocumentLine"), d.RowVersion,
            UserId = userId,
        }, ct));
    }

    public Task BeginValidationAsync(int companyId, int id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("inv.usp_StockDocument_BeginValidation", new { CompanyId = companyId, Id = id, RowVersion = rowVersion }, ct));

    public Task<InventorySaved> MarkValidatedAsync(int companyId, int id, string number, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<InventorySaved>(session.Proc("inv.usp_StockDocument_MarkValidated",
            new { CompanyId = companyId, Id = id, Number = number, UserId = userId }, ct));

    public Task<int> CreateReversalAsync(int companyId, int id, DateOnly documentDate, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("inv.usp_StockDocument_CreateReversal", new
        {
            CompanyId = companyId, Id = id, DocumentDate = documentDate, RowVersion = rowVersion, UserId = userId,
        }, ct));

    public async Task<int?> MarkReversedAsync(int companyId, int id, int reversalId, string number, int userId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("inv.usp_StockDocument_MarkReversed",
            new { CompanyId = companyId, Id = id, ReversalId = reversalId, Number = number, UserId = userId }, ct)).ConfigureAwait(false);
        // Primul set e documentul de stornare, dat de inv.usp_StockDocument_MarkValidated.
        await grid.ReadAsync().ConfigureAwait(false);
        return await grid.ReadSingleOrDefaultAsync<int?>().ConfigureAwait(false);
    }

    public Task<InventorySaved> CancelAsync(int companyId, int id, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<InventorySaved>(session.Proc("inv.usp_StockDocument_Cancel",
            new { CompanyId = companyId, Id = id, RowVersion = rowVersion, UserId = userId }, ct));

    public Task<InventorySaved> ApproveAsync(int companyId, int id, bool approve, string? note, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<InventorySaved>(session.Proc("inv.usp_StockDocument_Approve",
            new { CompanyId = companyId, Id = id, Approve = approve, Note = note, RowVersion = rowVersion, UserId = userId }, ct));

    public async Task<IReadOnlyList<MovementReasonDto>> ReasonsAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ReasonRow>(session.Proc("inv.usp_MovementReason_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false))
        .Select(r => new MovementReasonDto(r.Id, r.Code, r.Name, r.Direction, r.VatTreatment, r.IsDeductible, r.RequiresAttachment, Money(r.ApprovalThreshold),
            r.ApproverRoleCode, r.NoPosting, r.CostSource, r.IsSystem, r.IsActive))
        .ToList();

    public Task<TransferPlan> PlanTransferAsync(int companyId, int documentId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<TransferPlan>(session.Proc("inv.usp_Transfer_Plan", new { CompanyId = companyId, DocumentId = documentId }, ct));

    public Task<int?> MarkShippedAsync(int companyId, int documentId, byte transferMode, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int?>(session.Proc("inv.usp_Transfer_MarkShipped",
            new { CompanyId = companyId, DocumentId = documentId, TransferMode = transferMode, UserId = userId }, ct));

    public Task<int> CreateReceiptAsync(int companyId, int shipmentId, DateOnly documentDate, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("inv.usp_TransitShipment_CreateReceipt", new
        {
            CompanyId = companyId, ShipmentId = shipmentId, DocumentDate = documentDate, UserId = userId,
        }, ct));

    public Task<InventorySaved> SaveReceiptAsync(int companyId, int id, string? notes, IReadOnlyList<ReceiptLineRecord> lines, byte[] rowVersion, int userId,
        CancellationToken ct)
    {
        var table = Tvp.Create(("LineId", typeof(long)), ("ReceivedQtyBase", typeof(decimal)), ("Resolution", typeof(byte)));
        foreach (var l in lines)
        {
            table.AddRow(l.LineId, l.ReceivedQtyBase, l.Resolution);
        }

        return session.Connection.QuerySingleAsync<InventorySaved>(session.Proc("inv.usp_StockDocument_SaveReceipt", new
        {
            CompanyId = companyId, Id = id, Notes = notes, Lines = table.AsTableValuedParameter("inv.tt_ReceiptLine"), RowVersion = rowVersion, UserId = userId,
        }, ct));
    }

    public Task<byte> RefreshShipmentAsync(int companyId, int shipmentId, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte>(session.Proc("inv.usp_TransitShipment_Refresh",
            new { CompanyId = companyId, ShipmentId = shipmentId, UserId = userId }, ct));

    public async Task<IReadOnlyList<TransitShipmentDto>> ShipmentsAsync(int companyId, int? toWarehouseId, bool openOnly, CancellationToken ct) =>
        (await session.Connection.QueryAsync<ShipmentRow>(session.Proc("inv.usp_TransitShipment_List",
            new { CompanyId = companyId, ToWarehouseId = toWarehouseId, OpenOnly = openOnly }, ct)).ConfigureAwait(false))
        .Select(r => new TransitShipmentDto(r.Id, r.NpDocumentId, r.NpNumber, r.FromWarehouseId, r.FromWarehouseCode, r.ToWarehouseId, r.ToWarehouseCode,
            r.ShippedDate, r.Status, r.AgeDays, r.DraftReceiptId)
        {
            Warehouses = new DocumentWarehouses(r.FromWarehouseDimensionId, r.ToWarehouseDimensionId),
        })
        .ToList();

    private sealed record ShipmentRow(int Id, int NpDocumentId, string? NpNumber, int FromWarehouseId, string FromWarehouseCode, int FromWarehouseDimensionId,
        int ToWarehouseId, string ToWarehouseCode, int ToWarehouseDimensionId, DateOnly ShippedDate, byte Status, int AgeDays, int? DraftReceiptId);

    private static string? Money(decimal? value) => value?.ToString("0.00", CultureInfo.InvariantCulture);

    public async Task MarkConstructionLinesAsync(int companyId, int documentId, IReadOnlyCollection<long> lineIds, CancellationToken ct)
    {
        await session.Connection.ExecuteAsync(session.Proc("inv.usp_StockDocumentLine_MarkConstruction",
            new { CompanyId = companyId, DocumentId = documentId, LineIds = Tvp.Ids(lineIds, "core.BigIdList") }, ct)).ConfigureAwait(false);
    }

    private sealed record ItemRow(int Id, string DocumentType, string? Number, DateOnly DocumentDate, byte Status, byte ApprovalStatus, bool IsReversal,
        int? FromWarehouseId, string? FromWarehouseCode, int? FromWarehouseDimensionId, int? ToWarehouseId, string? ToWarehouseCode,
        int? ToWarehouseDimensionId, string? ReasonName, decimal? TotalCost, int LineCount);

    private sealed record HeaderRow(int Id, string DocumentType, string? Number, DateOnly DocumentDate, DateOnly AccountingDate, int? FromDepotId,
        int? FromWarehouseId, string? FromWarehouseCode, int? FromWarehouseDimensionId, int? ToDepotId, int? ToWarehouseId, string? ToWarehouseCode,
        int? ToWarehouseDimensionId, int? ReasonId, string? ReasonCode, string? ReasonName, bool? RequiresAttachment, int? PartnerId, int? CostCenterId,
        int? ProjectId, int? EmployeeId, byte? TransferMode, int? TransitShipmentId, int? RelatedDocumentId, bool IsReversal, byte Status, byte ApprovalStatus,
        string? ApprovalNote, string? Notes, bool IsForcedNegative, decimal? TotalCost, DateTime? ValidatedAt, int? ReversedByDocumentId, int CreatedBy,
        DateTime CreatedAt, DateTime? ModifiedAt, byte[] RowVersion);

    private sealed record LineRow(long Id, int LineNumber, int ItemVariantId, string VariantCode, string ItemNameSnapshot, int? UomId, decimal Qty, decimal UomFactor,
        decimal QtyBase, decimal? UnitCost, int? FromDepotId, int? FromWarehouseId, int? ToDepotId, int? ToWarehouseId, int? CostCenterId, int? ProjectId,
        decimal? ReceivedQtyBase, decimal? DifferenceQtyBase, byte? DifferenceResolution, long? ReversedLineId, decimal? UnitCostPosted,
        decimal? CostAmountPosted, long? ShipmentLineId, string? LotCode, DateOnly? ExpiryDate, bool ConfirmNewExpiry, bool ToConstruction,
        int? EmployeeId, int? LocationId, bool IsInventoryObject, string? EmployeeName, string? LocationName, int? FromWarehouseDimensionId,
        int? ToWarehouseDimensionId);

    private sealed record ReasonRow(int Id, string Code, string Name, short Direction, byte VatTreatment, bool IsDeductible, bool RequiresAttachment,
        decimal? ApprovalThreshold, string? ApproverRoleCode, bool NoPosting, byte CostSource, bool IsSystem, bool IsActive);
}
