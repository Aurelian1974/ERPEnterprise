CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_SourceLines
    @CompanyId int,
    @Picks     nvarchar(max)
AS
BEGIN
    -- Liniile sursa ale unei facturi generate (02.04, A5 4.2, 4.3): din NIR (FF-NIR, linia NIR-ului validat, cu TVA-ul pus de NIR pe 4428 pe unitatea de baza) sau din
    -- comanda (FF-CF, linia comenzii trimise sau confirmate, cu pretul confirmat daca exista), din factura validata (FS-FF, cu tipul TVA, procentul deductibil si felul liniei)
    -- sau din returul validat (FS-RT, la pretul cerut furnizorului). @Picks = JSON {SourceDocumentType, SourceDocumentId, SourceLineId, Qty}
    -- (cantitatea de baza aleasa in asistent). Doar documentele firmei; furnizorul, moneda si cursul vin din document. Stornarea unui retur nu e sursa (R216).
    -- AlreadyInvoicedAtReceipt 1 = linia de NIR e legata activ de factura din care s-a facut (NIR-FF), deci nu are TVA pe 4428; dupa nota „se refactureaza” sau dupa
    -- stornarea interna a facturii e 0, iar linia se factureaza ca orice NIR (R218).
    -- Linia de NIR sau de comanda vine cu furnizorul efectiv: documentul inchis ramane pe furnizorul unit cu altul, iar factura e a celui pastrat (core.v_PartnerEffective,
    -- NUCLEU §7, R313).
    -- Cifrele (SP-29): SupplierInvoice.[Status] 3 si SupplierReturn.[Status] 3 = validat; SupplierInvoice.DocKind 1 = factura, 2 = avans; LineKind 1 = marfa (linia din
    -- retur); NonStockAssetKind 0 = nu e imobilizare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, p.Qty AS PickQtyBase, l.ItemVariantId, l.UomId, l.UomFactor, l.UnitPrice, l.DiscountPct, l.VatRateId,
           l.CostCenterId, l.ProjectId, COALESCE(e.EffectivePartnerId, r.PartnerId) AS PartnerId, r.CurrencyCode, r.ExchangeRate, it.IsStockable, r.Number AS SourceNumber,
           CASE WHEN l.AcceptedQtyBase = 0 THEN CAST(0 AS decimal(19,6)) ELSE CONVERT(decimal(19,6), l.VatAmountRon / l.AcceptedQtyBase) END AS ReceiptVatPerBaseRon,
           CASE WHEN EXISTS (SELECT 1 FROM purch.fn_ReceiptLineInvoicedBefore(@CompanyId, l.Id) AS b WHERE b.Qty > 0) THEN 1 ELSE 0 END AS AlreadyInvoicedAtReceipt,
           CAST(NULL AS varchar(10)) AS VatOperationType, CAST(NULL AS decimal(5,2)) AS DeductiblePct, CAST(NULL AS tinyint) AS LineKind,
           l.NonStockAssetKind,
           CASE WHEN l.AcceptedQtyBase = 0 THEN CAST(0 AS decimal(19,6)) ELSE CONVERT(decimal(19,6), l.NetAmountRon / l.AcceptedQtyBase) END AS ReceiptNetPerBaseRon
    FROM OPENJSON(@Picks) WITH (SourceDocumentType varchar(40), SourceDocumentId bigint, SourceLineId bigint, Qty decimal(19,6)) AS p
    JOIN purch.GoodsReceiptLine AS l ON p.SourceDocumentType = 'Purchasing.GoodsReceipt' AND l.Id = p.SourceLineId AND l.ReceiptId = p.SourceDocumentId
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId AND r.CompanyId = @CompanyId
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = r.PartnerId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    UNION ALL
    SELECT p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, p.Qty, l.ItemVariantId, l.UomId, CONVERT(decimal(19,6), l.QtyBase / l.Qty),
           COALESCE(l.ConfirmedUnitPrice, l.UnitPrice), l.DiscountPct, l.VatRateId, l.CostCenterId, l.ProjectId, COALESCE(e.EffectivePartnerId, o.PartnerId), o.CurrencyCode,
           CAST(1 AS decimal(19,8)), it.IsStockable, o.Number, CAST(0 AS decimal(19,6)), 0, NULL, NULL, NULL, CAST(0 AS tinyint), CAST(0 AS decimal(19,6))
    FROM OPENJSON(@Picks) WITH (SourceDocumentType varchar(40), SourceDocumentId bigint, SourceLineId bigint, Qty decimal(19,6)) AS p
    JOIN purch.PurchaseOrderLine AS l ON p.SourceDocumentType = 'Purchasing.PurchaseOrder' AND l.Id = p.SourceLineId AND l.OrderId = p.SourceDocumentId
    JOIN purch.PurchaseOrder AS o ON o.Id = l.OrderId AND o.CompanyId = @CompanyId
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    UNION ALL
    SELECT p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, p.Qty, l.ItemVariantId, l.UomId, l.UomFactor, l.UnitPrice, l.DiscountPct, l.VatRateId,
           l.CostCenterId, l.ProjectId, i.PartnerId, i.CurrencyCode, i.ExchangeRate, it.IsStockable, i.Number, CAST(0 AS decimal(19,6)), 0,
           l.VatOperationType, l.DeductiblePct, l.LineKind, CAST(0 AS tinyint), CAST(0 AS decimal(19,6))
    FROM OPENJSON(@Picks) WITH (SourceDocumentType varchar(40), SourceDocumentId bigint, SourceLineId bigint, Qty decimal(19,6)) AS p
    JOIN purch.SupplierInvoiceLine AS l ON p.SourceDocumentType = 'Purchasing.SupplierInvoice' AND l.Id = p.SourceLineId AND l.InvoiceId = p.SourceDocumentId
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId AND i.CompanyId = @CompanyId AND i.[Status] = 3 AND i.DocKind IN (1, 2)
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    UNION ALL
    SELECT p.SourceDocumentType, p.SourceDocumentId, p.SourceLineId, p.Qty, l.ItemVariantId, l.UomId, l.UomFactor, l.UnitPrice, l.DiscountPct, l.VatRateId,
           l.CostCenterId, l.ProjectId, r.PartnerId, r.CurrencyCode, r.ExchangeRate, it.IsStockable, r.Number, CAST(0 AS decimal(19,6)), 0, NULL, NULL, CAST(1 AS tinyint),
           CAST(0 AS tinyint), CAST(0 AS decimal(19,6))
    FROM OPENJSON(@Picks) WITH (SourceDocumentType varchar(40), SourceDocumentId bigint, SourceLineId bigint, Qty decimal(19,6)) AS p
    JOIN purch.SupplierReturnLine AS l ON p.SourceDocumentType = 'Purchasing.SupplierReturn' AND l.Id = p.SourceLineId AND l.ReturnId = p.SourceDocumentId
    JOIN purch.SupplierReturn AS r ON r.Id = l.ReturnId AND r.CompanyId = @CompanyId AND r.[Status] = 3 AND r.ReversalOfId IS NULL
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId;
END;
