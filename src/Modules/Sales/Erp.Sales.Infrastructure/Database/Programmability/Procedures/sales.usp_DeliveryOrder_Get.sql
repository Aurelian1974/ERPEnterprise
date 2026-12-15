CREATE OR ALTER PROCEDURE sales.usp_DeliveryOrder_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Dispozitia de livrare (02.03, V4 3.1) cu liniile (comanda, clientul, punctul, cat s-a cerut, pregatit si pus pe avize validate sau in ciorna) si
    -- alegerile pe loturi. Depozitul vede dispozitiile tuturor agentilor (fara filtrul de portofoliu).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT o.Id, o.Number, o.DocDate, o.TransactionTypeId, tt.Code AS TransactionCode, o.WarehouseId, o.DepotId, o.PlannedDate, o.DeliveryPlanId,
           p.Number AS DeliveryPlanNumber, o.AssignedToUserId, au.DisplayName AS AssignedToName, o.Priority, o.[Status], o.PackagesCount, o.PalletsCount,
           o.GrossWeightKg, o.VolumeM3, o.NoteToWarehouse, o.NeedsRework, o.OrderChanged, o.ReleasedAt, o.CompletedAt, o.CreatedAt, o.CreatedBy,
           u.DisplayName AS CreatedByName, o.RowVersion
    FROM sales.DeliveryOrder AS o
    JOIN core.TransactionType AS tt ON tt.Id = o.TransactionTypeId
    JOIN core.[User] AS u ON u.Id = o.CreatedBy
    LEFT JOIN core.[User] AS au ON au.Id = o.AssignedToUserId
    LEFT JOIN sales.DeliveryPlan AS p ON p.Id = o.DeliveryPlanId
    WHERE o.Id = @Id AND o.CompanyId = @CompanyId;

    SELECT l.Id, l.[LineNo], l.SalesOrderLineId, ol.SalesOrderId, so.Number AS SalesOrderNumber, l.PartnerId, pa.Name AS PartnerName, l.DeliveryPointId,
           l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, CAST(ISNULL(i.IsStockable, 0) AS bit) AS IsStockable, bu.Code AS UomCode,
           l.QtyRequested, l.QtyPicked, l.DifferenceReasonId, l.MinShelfLifeDays, l.GrossWeightKg,
           ISNULL((SELECT SUM(nl.QtyBase) FROM sales.SalesDeliveryNoteLine AS nl JOIN sales.SalesDeliveryNote AS n ON n.Id = nl.DeliveryNoteId
                   WHERE nl.DeliveryOrderLineId = l.Id AND n.IsReversal = 0 AND n.[Status] NOT IN (1, 9)), 0) AS DeliveredQtyBase,
           ISNULL((SELECT SUM(nl.QtyBase) FROM sales.SalesDeliveryNoteLine AS nl JOIN sales.SalesDeliveryNote AS n ON n.Id = nl.DeliveryNoteId
                   WHERE nl.DeliveryOrderLineId = l.Id AND n.IsReversal = 0 AND n.[Status] = 1), 0) AS DraftNoteQtyBase
    FROM sales.DeliveryOrderLine AS l
    JOIN sales.SalesOrderLine AS ol ON ol.Id = l.SalesOrderLineId
    JOIN sales.SalesOrder AS so ON so.Id = ol.SalesOrderId
    JOIN core.Partner AS pa ON pa.Id = l.PartnerId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS bu ON bu.Id = i.BaseUomId
    WHERE l.DeliveryOrderId = @Id AND EXISTS (SELECT 1 FROM sales.DeliveryOrder AS o WHERE o.Id = @Id AND o.CompanyId = @CompanyId)
    ORDER BY l.[LineNo];

    SELECT k.Id, k.LineId, k.LotId, k.SerialId, k.LotCode, k.ExpiryDate, k.QtyProposed, k.QtyPicked, k.LotOverrideReason, k.PickedBy, k.PickedAt,
           ISNULL((SELECT SUM(t.QtyBase) FROM sales.SalesDeliveryNoteLot AS t JOIN sales.SalesDeliveryNoteLine AS nl ON nl.Id = t.LineId
                   JOIN sales.SalesDeliveryNote AS n ON n.Id = nl.DeliveryNoteId
                   WHERE t.DeliveryOrderPickId = k.Id AND n.IsReversal = 0 AND n.[Status] NOT IN (1, 9)), 0) AS DeliveredQtyBase
    FROM sales.DeliveryOrderPick AS k
    JOIN sales.DeliveryOrderLine AS l ON l.Id = k.LineId
    WHERE l.DeliveryOrderId = @Id AND EXISTS (SELECT 1 FROM sales.DeliveryOrder AS o WHERE o.Id = @Id AND o.CompanyId = @CompanyId)
    ORDER BY l.[LineNo], k.Id;
END;
