CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_SourceLines
    @CompanyId int,
    @Picks     nvarchar(max)
AS
BEGIN
    -- Liniile sursa ale unei facturi generate (02.04, A5 4.2, 4.3): din NIR (FF-NIR, linia NIR-ului validat, cu TVA-ul pus de NIR pe 4428 pe unitatea de baza) sau din
    -- comanda (FF-CF, linia comenzii trimise sau confirmate, cu pretul confirmat daca exista). @Picks = JSON {SourceDocumentType, SourceDocumentId, SourceLineId, Qty}
    -- (cantitatea de baza aleasa in asistent). Doar documentele firmei; furnizorul, moneda si cursul vin din document.
    SET NOCOUNT ON;

    SELECT p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, p.Qty AS PickQtyBase, l.ItemVariantId, l.UomId, l.UomFactor, l.UnitPrice, l.DiscountPct, l.VatRateId,
           l.CostCenterId, l.ProjectId, r.PartnerId, r.CurrencyCode, r.ExchangeRate, it.IsStockable, r.Number AS SourceNumber,
           CASE WHEN l.AcceptedQtyBase = 0 THEN CAST(0 AS decimal(19,6)) ELSE CONVERT(decimal(19,6), l.VatAmountRon / l.AcceptedQtyBase) END AS ReceiptVatPerBaseRon,
           CASE WHEN EXISTS (SELECT 1 FROM purch.GoodsReceiptLineSource AS s WHERE s.LineId = l.Id AND s.SourceDocumentType = 'Purchasing.SupplierInvoice') THEN 1 ELSE 0 END
               AS AlreadyInvoicedAtReceipt
    FROM OPENJSON(@Picks) WITH (SourceDocumentType varchar(40), SourceDocumentId bigint, SourceLineId bigint, Qty decimal(19,6)) AS p
    JOIN purch.GoodsReceiptLine AS l ON p.SourceDocumentType = 'Purchasing.GoodsReceipt' AND l.Id = p.SourceLineId AND l.ReceiptId = p.SourceDocumentId
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId AND r.CompanyId = @CompanyId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    UNION ALL
    SELECT p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, p.Qty, l.ItemVariantId, l.UomId, CONVERT(decimal(19,6), l.QtyBase / l.Qty),
           COALESCE(l.ConfirmedUnitPrice, l.UnitPrice), l.DiscountPct, l.VatRateId, l.CostCenterId, l.ProjectId, o.PartnerId, o.CurrencyCode, CAST(1 AS decimal(19,8)),
           it.IsStockable, o.Number, CAST(0 AS decimal(19,6)), 0
    FROM OPENJSON(@Picks) WITH (SourceDocumentType varchar(40), SourceDocumentId bigint, SourceLineId bigint, Qty decimal(19,6)) AS p
    JOIN purch.PurchaseOrderLine AS l ON p.SourceDocumentType = 'Purchasing.PurchaseOrder' AND l.Id = p.SourceLineId AND l.OrderId = p.SourceDocumentId
    JOIN purch.PurchaseOrder AS o ON o.Id = l.OrderId AND o.CompanyId = @CompanyId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId;
END;
