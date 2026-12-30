CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_CreditedInvoices
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Factura din care scade fiecare linie a notei de credit @Id (02.04, A5 4.11; R160, R215), la validarea ei: la nota din factura (FS-FF), factura liniei; la
    -- nota din retur (FS-RT), factura validata a marfii returnate, dupa legaturile active ale liniei de NIR cu facturile, in ambele sensuri. Marfa facturata pe mai
    -- multe facturi: cea mai noua care are cel putin cantitatea liniei, altfel cea cu cantitatea cea mai mare. Linia fara factura (manuala sau din returul fara
    -- NIR) lipseste din rezultat. Doar din firma data.
    -- Cifrele: SupplierInvoice.[Status] 3 = validata; core.DocumentLink.State 2 = legatura activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id AS LineId, s.Id AS InvoiceId
    FROM purch.SupplierInvoice AS n
    JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = n.Id
    JOIN purch.SupplierInvoice AS s ON s.Id = l.SourceDocumentId AND s.CompanyId = @CompanyId
    WHERE n.Id = @Id AND n.CompanyId = @CompanyId AND l.SourceDocumentType = 'Purchasing.SupplierInvoice'
    UNION ALL
    SELECT l.Id, x.InvoiceId
    FROM purch.SupplierInvoice AS n
    JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = n.Id
    JOIN purch.SupplierReturnLine AS rl ON rl.Id = l.SourceLineId
    JOIN purch.GoodsReceiptLine AS gl ON gl.Id = rl.SourceReceiptLineId
    CROSS APPLY (
        SELECT TOP (1) q.InvoiceId
        FROM (SELECT d.DestDocumentId AS InvoiceId, d.Qty
              FROM core.DocumentLink AS d
              WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = gl.Id AND d.ConsumptionGroup = 'INVOICE'
                AND d.DestDocumentType = 'Purchasing.SupplierInvoice' AND d.State = 2
              UNION ALL
              SELECT d.SourceDocumentId, d.Qty
              FROM core.DocumentLink AS d
              WHERE d.CompanyId = @CompanyId AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.DestDocumentId = gl.ReceiptId AND d.DestLineId = gl.Id
                AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2) AS q
        JOIN purch.SupplierInvoice AS i ON i.Id = q.InvoiceId AND i.CompanyId = @CompanyId AND i.[Status] = 3
        GROUP BY q.InvoiceId
        ORDER BY CASE WHEN SUM(q.Qty) >= ABS(l.QtyBase) THEN 0 ELSE 1 END, CASE WHEN SUM(q.Qty) >= ABS(l.QtyBase) THEN 0 ELSE SUM(q.Qty) END DESC, q.InvoiceId DESC) AS x
    WHERE n.Id = @Id AND n.CompanyId = @CompanyId AND l.SourceDocumentType = 'Purchasing.SupplierReturn';
END;
