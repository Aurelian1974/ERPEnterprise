CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_SourceLines
    @CompanyId int,
    @Picks     nvarchar(max)
AS
BEGIN
    -- Maparea liniilor sursa alese in asistentul de generare pe liniile NIR-ului (02.04, A4 4.2 pasul 3): comanda (GoodsReceipt.FromOrder), avizul
    -- (GoodsReceipt.FromDeliveryNote), factura (GoodsReceipt.FromInvoice: NIR-FF si factura cu receptie, A5 4.3) si factura de import (GoodsReceipt.FromImport, A6 4.4).
    -- @Picks = tablou JSON {SourceDocumentType, SourceDocumentId, SourceLineId, Qty}, cu Qty in UM de baza a sursei. Intoarce pe fiecare
    -- linie varianta, UM si factorul ei (UM de cumparare → baza), pretul, reducerea, TVA-ul, dimensiunile, furnizorul, moneda, gestiunea propusa (a comenzii sau a
    -- avizului), comanda din spatele liniei (pe aviz: prin legatura DELIVER), lotul si termenul declarate pe aviz, daca articolul e stocabil si UM de baza.
    -- Doar liniile din firma data. Legaturile citite: State = 2 (activa); factura: [Status] = 3 (validata), LineKind = 1 (marfa).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @P TABLE (SourceDocumentType varchar(40) NOT NULL, SourceDocumentId bigint NOT NULL, SourceLineId bigint NOT NULL, Qty decimal(19,6) NOT NULL);
    INSERT INTO @P
    SELECT SourceDocumentType, SourceDocumentId, SourceLineId, Qty
    FROM OPENJSON(@Picks) WITH (SourceDocumentType varchar(40) '$.SourceDocumentType', SourceDocumentId bigint '$.SourceDocumentId',
        SourceLineId bigint '$.SourceLineId', Qty decimal(19,6) '$.Qty')
    WHERE SourceLineId IS NOT NULL;

    SELECT p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, p.Qty AS PickQtyBase, l.ItemVariantId, l.UomId, CAST(l.QtyBase / l.Qty AS decimal(19,6)) AS UomFactor,
           CAST(l.UnitPrice AS decimal(19,6)) AS UnitPrice, l.DiscountPct, l.VatRateId, l.CostCenterId, l.ProjectId, o.PartnerId, o.CurrencyCode,
           o.DeliveryWarehouseId AS WarehouseId, CAST(NULL AS int) AS DepotId, o.Id AS OrderId, l.Id AS OrderLineId, o.DocDate AS SourceDate, CAST(NULL AS bigint) AS NoteId,
           CAST(NULL AS nvarchar(40)) AS SupplierDocNo, CAST(NULL AS date) AS SupplierDocDate, CAST(NULL AS nvarchar(60)) AS DeclaredLotCode,
           CAST(NULL AS date) AS DeclaredExpiryDate, i.IsStockable, i.BaseUomId
    FROM @P AS p
    JOIN purch.PurchaseOrderLine AS l ON l.Id = p.SourceLineId
    JOIN purch.PurchaseOrder AS o ON o.Id = l.OrderId AND o.CompanyId = @CompanyId AND o.Id = p.SourceDocumentId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    WHERE p.SourceDocumentType = 'Purchasing.PurchaseOrder'
    UNION ALL
    SELECT p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, p.Qty, nl.ItemVariantId, nl.UomId, CAST(nl.QtyBase / nl.Qty AS decimal(19,6)),
           CAST(ISNULL(nl.UnitPrice, ol.UnitPrice) AS decimal(19,6)), ISNULL(ol.DiscountPct, 0), ISNULL(ol.VatRateId, i.DefaultVatRateId), ol.CostCenterId, ol.ProjectId, n.PartnerId,
           ISNULL(o.CurrencyCode, 'RON'), n.WarehouseId, n.DepotId, o.Id, ol.Id, n.SupplierDocDate, n.Id, n.SupplierDocNo, n.SupplierDocDate, nl.DeclaredLotCode,
           nl.DeclaredExpiryDate, i.IsStockable, i.BaseUomId
    FROM @P AS p
    JOIN purch.SupplierDeliveryNoteLine AS nl ON nl.Id = p.SourceLineId
    JOIN purch.SupplierDeliveryNote AS n ON n.Id = nl.NoteId AND n.CompanyId = @CompanyId AND n.Id = p.SourceDocumentId
    JOIN core.ItemVariant AS v ON v.Id = nl.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    OUTER APPLY (SELECT TOP (1) d.SourceLineId AS OrderLineId FROM core.DocumentLink AS d
                 WHERE d.DestDocumentType = 'Purchasing.SupplierDeliveryNote' AND d.DestLineId = nl.Id AND d.ConsumptionGroup = 'DELIVER' AND d.State = 2
                 ORDER BY d.Id) AS dl
    LEFT JOIN purch.PurchaseOrderLine AS ol ON ol.Id = dl.OrderLineId
    LEFT JOIN purch.PurchaseOrder AS o ON o.Id = ol.OrderId
    WHERE p.SourceDocumentType = 'Purchasing.SupplierDeliveryNote'
    UNION ALL
    -- Factura validata: linia de marfa, cu pretul si moneda ei; gestiunea o da asistentul sau factura cu receptie.
    SELECT p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, p.Qty, il.ItemVariantId, il.UomId, il.UomFactor, il.UnitPrice, il.DiscountPct, il.VatRateId,
           il.CostCenterId, il.ProjectId, i.PartnerId, i.CurrencyCode, CAST(NULL AS int), CAST(NULL AS int), CAST(NULL AS bigint), CAST(NULL AS bigint), i.DocumentDate,
           CAST(NULL AS bigint), i.SupplierDocNo, i.DocumentDate, CAST(NULL AS nvarchar(60)), CAST(NULL AS date), it.IsStockable, it.BaseUomId
    FROM @P AS p
    JOIN purch.SupplierInvoiceLine AS il ON il.Id = p.SourceLineId AND il.LineKind = 1
    JOIN purch.SupplierInvoice AS i ON i.Id = il.InvoiceId AND i.CompanyId = @CompanyId AND i.Id = p.SourceDocumentId AND i.[Status] = 3
    JOIN core.ItemVariant AS v ON v.Id = il.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    WHERE p.SourceDocumentType = 'Purchasing.SupplierInvoice'
    ORDER BY SourceDocumentId, SourceLineId;
END;
