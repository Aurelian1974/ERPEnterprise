CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_OpenAdvances
    @CompanyId int,
    @InvoiceId bigint
AS
BEGIN
    -- Avansurile de regularizat pe o factura (02.04, A5 4.9): facturile de avans validate ale comenzilor din spatele liniilor ei (linia comenzii, direct sau prin NIR), cu
    -- restul fara TVA = avansul − regularizarile facturilor validate (fara factura data), in ordinea datei. Doar avansurile cu rest pozitiv.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Orders AS (
        SELECT DISTINCT pl.OrderId
        FROM purch.SupplierInvoiceLine AS l
        JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId AND i.CompanyId = @CompanyId
        LEFT JOIN purch.GoodsReceiptLineSource AS s ON l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND s.LineId = l.SourceLineId
            AND s.SourceDocumentType = 'Purchasing.PurchaseOrder'
        JOIN purch.PurchaseOrderLine AS pl ON pl.Id = CASE WHEN l.SourceDocumentType = 'Purchasing.PurchaseOrder' THEN l.SourceLineId ELSE s.SourceLineId END
        WHERE l.InvoiceId = @InvoiceId
    )
    SELECT a.Id AS AdvanceInvoiceId, a.Number, al.ItemVariantId, al.UomId, al.VatRateId, al.VatOperationType, a.CurrencyCode,
           CAST(a.NetAmount - ISNULL((SELECT SUM(-r.NetAmount) FROM purch.SupplierInvoiceLine AS r JOIN purch.SupplierInvoice AS ri ON ri.Id = r.InvoiceId
                                      WHERE r.AdvanceInvoiceId = a.Id AND ri.[Status] = 3 AND ri.Id <> @InvoiceId), 0) AS decimal(19,4)) AS RemainingNet
    FROM purch.SupplierInvoice AS a
    JOIN Orders AS o ON o.OrderId = a.AdvanceOrderId
    CROSS APPLY (SELECT TOP (1) x.ItemVariantId, x.UomId, x.VatRateId, x.VatOperationType FROM purch.SupplierInvoiceLine AS x
                 WHERE x.InvoiceId = a.Id AND x.LineKind = 4 ORDER BY x.LineNumber) AS al
    WHERE a.CompanyId = @CompanyId AND a.DocKind = 2 AND a.[Status] = 3
      AND a.NetAmount - ISNULL((SELECT SUM(-r.NetAmount) FROM purch.SupplierInvoiceLine AS r JOIN purch.SupplierInvoice AS ri ON ri.Id = r.InvoiceId
                                WHERE r.AdvanceInvoiceId = a.Id AND ri.[Status] = 3 AND ri.Id <> @InvoiceId), 0) > 0
    ORDER BY a.DocumentDate, a.Id;
END;
