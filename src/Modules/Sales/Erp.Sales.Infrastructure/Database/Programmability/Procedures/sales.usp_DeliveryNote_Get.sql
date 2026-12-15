CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_Get
    @CompanyId int,
    @Id        bigint,
    @UserId    int,
    @Today     date
AS
BEGIN
    -- Avizul cu liniile si loturile (02.03, V4 3.2), doar daca clientul e vizibil utilizatorului (V1 3.8). Linia arata cat s-a stornat (AV-STO) si cat s-a
    -- facturat (legaturile INVOICE active), lotul cat s-a stornat din el (si in ciorna, ca stornarea urmatoare sa nu-l mai ia; linia: validat si in ciorna separat), dispozitia, planul,
    -- confirmarea livrarii (V4 3.8) si masa si codul NC ale articolului (e-Transport).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    IF NOT EXISTS (SELECT 1 FROM sales.SalesDeliveryNote AS d WHERE d.Id = @Id AND d.CompanyId = @CompanyId
                   AND (@Scope = 1 OR d.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today))))
        SET @Id = NULL;

    SELECT d.Id, d.Number, d.DocDate, d.TransactionTypeId, tt.Code AS TransactionCode, tt.Behavior, d.IsInvoiceDelivery, d.IsReversal, d.ReversalOfId,
           r.Number AS ReversalOfNumber, d.ReasonId, d.ReasonNote, d.PartnerId, pa.Name AS PartnerName, d.DeliveryPointId, d.PayerPartnerId, d.WarehouseId,
           d.DepotId, d.CustomerOrderRef, d.CurrencyCode, d.ExchangeRate, d.ShippingMethodId, d.CarrierPartnerId, d.VehicleNo, d.TrailerNo, d.DriverName,
           d.DelegateName, d.DelegateIdDocument, d.DispatchAt, d.PackagesCount, d.NetWeightKg, d.GrossWeightKg, d.ETransportStatus, d.Uit, d.UitValidUntil,
           d.NetAmount, d.VatAmount, d.TotalAmount, d.NetAmountRon, d.VatAmountRon, d.TotalAmountRon, d.CostAmountRon, d.PrintValues, d.[Status],
           d.NoteToCustomer, d.CreatedAt, d.CreatedBy, u.DisplayName AS CreatedByName, d.ValidatedAt, d.RowVersion, d.DeliveryOrderId,
           dor.Number AS DeliveryOrderNumber, d.ConsignmentWarehouseId, d.DeliveryPlanId, pl.Number AS DeliveryPlanNumber, d.DeliveredAt, d.ReceivedByName,
           d.PodAttachmentId, d.ConfirmedAt, ISNULL(pad.CountryCode, pa.CountryCode) AS DestinationCountryCode
    FROM sales.SalesDeliveryNote AS d
    JOIN core.TransactionType AS tt ON tt.Id = d.TransactionTypeId
    JOIN core.Partner AS pa ON pa.Id = d.PartnerId
    JOIN core.[User] AS u ON u.Id = d.CreatedBy
    LEFT JOIN sales.SalesDeliveryNote AS r ON r.Id = d.ReversalOfId
    LEFT JOIN sales.DeliveryOrder AS dor ON dor.Id = d.DeliveryOrderId
    LEFT JOIN sales.DeliveryPlan AS pl ON pl.Id = d.DeliveryPlanId
    LEFT JOIN sales.CustomerDeliveryPoint AS dp ON dp.Id = d.DeliveryPointId
    LEFT JOIN core.PartnerAddress AS pad ON pad.Id = dp.PartnerAddressId
    WHERE d.Id = @Id;

    SELECT l.Id, l.[LineNo], l.SalesOrderLineId, ol.SalesOrderId, o.Number AS SalesOrderNumber, l.ReversalOfLineId, l.ItemVariantId, v.Code AS VariantCode,
           v.Name AS VariantName, CAST(ISNULL(i.IsStockable, 0) AS bit) AS IsStockable, l.UomId, uom.Code AS UomCode, l.Qty, l.QtyBase, l.ListPrice, l.UnitPrice,
           l.DiscountPct, l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount, l.NetAmountRon, l.VatAmountRon, l.UnitCostRon, l.CostAmountRon,
           l.CustomerItemCode, l.MinShelfLifeDays,
           ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x JOIN sales.SalesDeliveryNote AS xd ON xd.Id = x.DeliveryNoteId
                   WHERE x.ReversalOfLineId = l.Id AND xd.[Status] = 3), 0)
               + ISNULL((SELECT SUM(rl.UninvoicedQty) FROM sales.CustomerReturnLine AS rl WHERE rl.DeliveryNoteLineId = l.Id), 0) AS ReversedQtyBase,
           ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k WHERE k.SourceDocumentType = N'Sales.DeliveryNote' AND k.SourceLineId = l.Id
                     AND k.ConsumptionGroup = 'INVOICE' AND k.State = 2), 0) AS InvoicedQtyBase,
           l.DeliveryOrderLineId, l.ReceivedQtyBase, l.ReceiveDifferenceReasonId,
           ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x JOIN sales.SalesDeliveryNote AS xd ON xd.Id = x.DeliveryNoteId
                   WHERE x.ReversalOfLineId = l.Id AND xd.[Status] = 1), 0) AS PendingReversalQtyBase,
           ISNULL(i.GrossWeightKg, 0) AS UnitGrossWeightKg, ISNULL(i.NetWeightKg, 0) AS UnitNetWeightKg, i.CnCode
    FROM sales.SalesDeliveryNoteLine AS l
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS uom ON uom.Id = l.UomId
    LEFT JOIN sales.SalesOrderLine AS ol ON ol.Id = l.SalesOrderLineId
    LEFT JOIN sales.SalesOrder AS o ON o.Id = ol.SalesOrderId
    WHERE l.DeliveryNoteId = @Id
    ORDER BY l.[LineNo];

    SELECT t.Id, t.LineId, t.LotId, t.SerialId, t.LotCode, t.ExpiryDate, t.QtyBase, t.ReversalOfLotId, t.StockMovementId, t.UnitCostRon, t.CostAmountRon,
           ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLot AS x JOIN sales.SalesDeliveryNoteLine AS xl ON xl.Id = x.LineId
                   JOIN sales.SalesDeliveryNote AS xd ON xd.Id = xl.DeliveryNoteId WHERE x.ReversalOfLotId = t.Id AND xd.[Status] IN (1, 3)), 0) AS ReversedQtyBase,
           t.DeliveryOrderPickId
    FROM sales.SalesDeliveryNoteLot AS t JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = t.LineId
    WHERE l.DeliveryNoteId = @Id
    ORDER BY l.[LineNo], t.Id;
END;
