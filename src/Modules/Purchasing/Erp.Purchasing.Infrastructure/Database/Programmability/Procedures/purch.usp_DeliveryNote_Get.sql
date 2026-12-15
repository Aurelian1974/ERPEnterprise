CREATE OR ALTER PROCEDURE purch.usp_DeliveryNote_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Avizul furnizorului (02.04, A4 3.1): antetul, liniile cu ce s-a primit deja pe NIR-uri (RECEIVE activ) si ce e in NIR-uri in ciorna, comenzile din care vine
    -- (legaturile DELIVER) si NIR-urile legate. Seturi: antet, linii, comenzi, NIR-uri.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT n.Id, n.Number, n.TransactionTypeId, t.Code AS TransactionCode, n.PartnerId, p.Name AS PartnerName, n.DepotId, n.WarehouseId, n.SupplierDocNo, n.SupplierDocDate,
           n.ArrivedAt, n.VehicleNo, n.DriverName, n.CarrierPartnerId, n.TransportUit, n.[Status], n.Notes, n.CreatedBy, n.RowVersion
    FROM purch.SupplierDeliveryNote AS n
    JOIN core.Partner AS p ON p.Id = n.PartnerId
    JOIN core.TransactionType AS t ON t.Id = n.TransactionTypeId
    WHERE n.Id = @Id AND n.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.ItemVariantId, v.Code AS VariantCode, CASE WHEN it.Name = v.Name THEN v.Name ELSE it.Name + N' · ' + v.Name END AS VariantName, l.UomId, u.Code AS UomCode, l.Qty, l.QtyBase, l.SupplierItemCode,
           l.DeclaredLotCode, l.DeclaredExpiryDate, l.UnitPrice,
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.SupplierDeliveryNote' AND d.SourceLineId = l.Id
                     AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2), 0) AS ReceivedBase,
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.SupplierDeliveryNote' AND d.SourceLineId = l.Id
                     AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 1), 0) AS DraftBase,
           (SELECT TOP (1) d.SourceLineId FROM core.DocumentLink AS d WHERE d.DestDocumentType = 'Purchasing.SupplierDeliveryNote' AND d.DestLineId = l.Id
                     AND d.ConsumptionGroup = 'DELIVER' AND d.State = 2) AS OrderLineId
    FROM purch.SupplierDeliveryNoteLine AS l
    JOIN purch.SupplierDeliveryNote AS n ON n.Id = l.NoteId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    WHERE n.Id = @Id AND n.CompanyId = @CompanyId
    ORDER BY l.LineNumber;

    SELECT DISTINCT o.Id AS OrderId, o.Number
    FROM core.DocumentLink AS d
    JOIN purch.PurchaseOrder AS o ON o.Id = d.SourceDocumentId
    WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.DestDocumentType = 'Purchasing.SupplierDeliveryNote' AND d.DestDocumentId = @Id
      AND d.State = 2;

    SELECT DISTINCT r.Id AS ReceiptId, r.Number, r.[Status]
    FROM core.DocumentLink AS d
    JOIN purch.GoodsReceipt AS r ON r.Id = d.DestDocumentId
    WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.SupplierDeliveryNote' AND d.SourceDocumentId = @Id AND d.DestDocumentType = 'Purchasing.GoodsReceipt'
      AND d.State IN (1, 2) AND r.[Status] <> 9;
END;
