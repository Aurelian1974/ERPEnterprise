CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_MatchData
    @CompanyId int,
    @InvoiceId bigint
AS
BEGIN
    -- Datele potrivirii comanda–NIR–factura (02.04, A5 4.4), pe fiecare linie a facturii: pentru linia din NIR pretul net pe unitatea de baza al NIR-ului (in moneda lui) si
    -- cantitatea acceptata inca nefacturata de alte facturi validate si nici inaintea receptiei (NIR-ul facut din factura, purch.fn_ReceiptLineInvoicedBefore,
    -- R218); comanda din spatele NIR-ului sau comanda sursa a liniei (FF-CF), cu pretul net pe unitatea de baza.
    -- Linia de factura eliberata de o nota de credit „se refactureaza” validata nu mai ocupa NIR-ul (A5 4.11, R210): nota e DocKind 3 (nota de credit),
    -- IsInternalReversal 0 (primita de la furnizor), [Status] 3 (validata), CreditReason 2 (se refactureaza).
    -- Celelalte facturi care ocupa NIR-ul: purch.SupplierInvoice.[Status] 3 = validata si DocKind 1 = factura (nu avans, nu nota de credit).
    -- Al doilea set: randurile de urmarire ale liniilor NIR (tintele corectiei CA, A4 regula 3).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id AS LineId, gl.Id AS ReceiptLineId,
           CASE WHEN gl.Id IS NULL THEN NULL
                WHEN gl.AcceptedQtyBase > 0 THEN CONVERT(decimal(19,6), gl.NetAmount / gl.AcceptedQtyBase)
                ELSE CONVERT(decimal(19,6), gl.UnitPrice * (1 - gl.DiscountPct / 100) / gl.UomFactor) END AS ReceiptNetUnitPrice,
           CASE WHEN gl.Id IS NULL THEN NULL
                ELSE gl.AcceptedQtyBase - ISNULL((SELECT SUM(o.QtyBase) FROM purch.SupplierInvoiceLine AS o JOIN purch.SupplierInvoice AS oi ON oi.Id = o.InvoiceId
                                                  WHERE o.SourceDocumentType = 'Purchasing.GoodsReceipt' AND o.SourceLineId = gl.Id AND oi.[Status] = 3
                                                    AND oi.DocKind = 1 AND oi.Id <> @InvoiceId
                                                    AND NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine AS nl JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
                                                                    WHERE nl.SourceDocumentType = 'Purchasing.SupplierInvoice' AND nl.SourceLineId = o.Id
                                                                      AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] = 3 AND n.CreditReason = 2)), 0)
                     - b.CoveredQty END AS ReceiptOpenQtyBase,
           pl.Id AS OrderLineId,
           CASE WHEN pl.Id IS NULL OR pl.QtyBase = 0 THEN NULL
                ELSE CONVERT(decimal(19,6), COALESCE(pl.ConfirmedUnitPrice, pl.UnitPrice) * (1 - pl.DiscountPct / 100) * pl.Qty / pl.QtyBase) END AS OrderNetUnitPrice
    FROM purch.SupplierInvoiceLine AS l
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId AND i.CompanyId = @CompanyId
    LEFT JOIN purch.GoodsReceiptLine AS gl ON l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND gl.Id = l.SourceLineId
    CROSS APPLY purch.fn_ReceiptLineInvoicedBefore(@CompanyId, gl.Id) AS b
    OUTER APPLY (SELECT TOP (1) s.SourceLineId FROM purch.GoodsReceiptLineSource AS s
                 WHERE s.LineId = gl.Id AND s.SourceDocumentType = 'Purchasing.PurchaseOrder' ORDER BY s.Id) AS rs
    LEFT JOIN purch.PurchaseOrderLine AS pl ON pl.Id = CASE WHEN l.SourceDocumentType = 'Purchasing.PurchaseOrder' THEN l.SourceLineId ELSE rs.SourceLineId END
    WHERE l.InvoiceId = @InvoiceId
    ORDER BY l.LineNumber;

    SELECT t.Id AS TrackingId, t.LineId AS ReceiptLineId, t.QtyBase
    FROM purch.SupplierInvoiceLine AS l
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId AND i.CompanyId = @CompanyId
    JOIN purch.GoodsReceiptLineTracking AS t ON l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND t.LineId = l.SourceLineId
    WHERE l.InvoiceId = @InvoiceId AND t.QtyBase > 0
    ORDER BY t.LineId, t.Seq;
END;
