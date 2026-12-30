CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_ReceiptLinks
    @CompanyId      int,
    @InvoiceLineIds core.BigIdList READONLY,
    @NoteId         bigint = NULL
AS
BEGIN
    -- Liniile de NIR facute din liniile de factura date (factura sosita inaintea marfii; 02.04, A5 4.11, R218), cate un rand pe legatura factura -> NIR (grupul RECEIVE).
    -- @InvoiceLineIds = Id-urile liniilor de factura. Fara @NoteId: legaturile active, pe care nota „se refactureaza” sau stornarea interna a facturii le dezactiveaza.
    -- Cu @NoteId (nota de credit care se storneaza): cele pe care nota le-a dezactivat si pe care stornarea ei le leaga la loc.
    -- AccountingDate = data contabila a NIR-ului; VatAmountRon = TVA-ul liniei de NIR, in lei; ReturnedQtyBase, ReturnNumber = returnat din ea, pe retururi validate, si
    -- primul retur; IsReversed 1 = linia are NIR de stornare. Doar din firma data; NIR-urile sunt deja blocate de purch.usp_PurchaseDocument_Lock.
    -- Cifrele (SP-29): core.DocumentLink.State 0 = legatura inactiva, 2 = activa; SupplierReturn.[Status] 3 = validat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.SourceLineId AS InvoiceLineId, r.Id AS ReceiptId, r.Number AS ReceiptNumber, r.PartnerId, r.AccountingDate, gl.Id AS ReceiptLineId, gl.VatAmountRon,
           ISNULL((SELECT SUM(ABS(x.QtyBase)) FROM purch.SupplierReturnLine AS x JOIN purch.SupplierReturn AS xr ON xr.Id = x.ReturnId
                   WHERE x.SourceReceiptLineId = gl.Id AND xr.CompanyId = @CompanyId AND xr.[Status] = 3), 0) AS ReturnedQtyBase,
           (SELECT TOP (1) xr.Number FROM purch.SupplierReturnLine AS x JOIN purch.SupplierReturn AS xr ON xr.Id = x.ReturnId
            WHERE x.SourceReceiptLineId = gl.Id AND xr.CompanyId = @CompanyId AND xr.[Status] = 3 ORDER BY xr.Id) AS ReturnNumber,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv WHERE rv.ReversalOfLineId = gl.Id) THEN 1 ELSE 0 END AS bit) AS IsReversed
    FROM (SELECT DISTINCT Id FROM @InvoiceLineIds) AS j
    JOIN core.DocumentLink AS d ON d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceLineId = j.Id AND d.ConsumptionGroup = 'RECEIVE'
                               AND d.CompanyId = @CompanyId AND d.DestDocumentType = 'Purchasing.GoodsReceipt'
    JOIN purch.GoodsReceiptLine AS gl ON gl.Id = d.DestLineId
    JOIN purch.GoodsReceipt AS r ON r.Id = gl.ReceiptId AND r.CompanyId = @CompanyId
    WHERE (@NoteId IS NULL AND d.State = 2)
       OR (@NoteId IS NOT NULL AND d.State = 0 AND d.DeactivatedByDocumentType = 'Purchasing.SupplierCreditNote' AND d.DeactivatedByDocumentId = @NoteId)
    ORDER BY r.Id, gl.Id;
END;
