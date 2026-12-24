CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_CreditContext
    @CompanyId      int,
    @InvoiceLineIds core.BigIdList READONLY,
    @ReturnLineIds  core.BigIdList READONLY,
    @ExcludeId      bigint = NULL,
    @Lock           bit = 0
AS
BEGIN
    -- Cantitatile dupa care se judeca o nota de credit (02.04, A5 4.11; R210, livrarea 2), pe fiecare linie sursa a ei: @InvoiceLineIds = liniile de
    -- factura creditate (nota FS-FF), @ReturnLineIds = liniile de retur creditate (nota FS-RT); randul intors poarta tipul sursei. @ExcludeId = nota judecata, ca
    -- liniile ei sa nu intre la „creditat deja”. Regulile (motivul, limitele, refuzurile) sunt ale handlerului; procedura numai citeste, doar din firma data.
    -- Pe linia de factura: QtyBase = cantitatea facturata; ReceiptLineId = linia de NIR din care vine linia (NULL: linie fara NIR); LinkedQtyBase = cantitatea
    -- legata activ de NIR (cea receptionata si facturata de linie; restul pana la QtyBase e facturat in plus); CreditedQtyBase = creditat deja de alte note FS-FF
    -- validate; ReturnedQtyBase = marfa returnata din linia de NIR, pe retururi validate; ReceiptVatAmountRon / ReceiptNetAmountRon = TVA-ul si valoarea NIR-ului
    -- purtate de linia facturii (trec cu minus pe nota „se refactureaza”); ReceivedAfterQtyBase = cantitatea liniei receptionata dupa factura (factura sosita
    -- inaintea marfii: legaturile factura -> NIR, grupul RECEIVE, in ciorna sau active), pe care „se refactureaza” e refuzata. Pe linia de retur e 0.
    -- Pe linia de retur: QtyBase = cantitatea returnata pe linie; ReceiptLineId = linia de NIR a returului; ReceivedQtyBase = receptionat pe linia de NIR;
    -- LinkedQtyBase = facturat, adica legaturile active dintre linia de NIR si facturi (NIR -> factura, grupul INVOICE, si factura -> NIR, grupul RECEIVE, la factura
    -- sosita inaintea marfii); ReturnedQtyBase = returnat din linia de NIR, pe retururi validate; CreditedQtyBase = creditat deja prin alte note FS-RT validate.
    -- @Lock = 1 (la validarea notei, in tranzactia ei): blocheaza pana la sfarsitul tranzactiei randurile facturilor corectate (aceeasi blocare ca la stornarea
    -- facturii) si randurile NIR-urilor retururilor, ca doua note pornite simultan sa nu treaca amandoua de aceeasi limita.
    -- Cifrele: [Status] 3 = document validat (factura, nota, retur); DocKind 3 = nota de credit; IsInternalReversal 0 = nota primita de la furnizor (nu stornarea
    -- interna); core.DocumentLink.State 1 = legatura in ciorna, 2 = legatura activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Source TABLE (SourceDocumentType varchar(40) NOT NULL, SourceLineId bigint NOT NULL, PRIMARY KEY (SourceDocumentType, SourceLineId));
    INSERT INTO @Source (SourceDocumentType, SourceLineId)
    SELECT DISTINCT 'Purchasing.SupplierInvoice', j.Id FROM @InvoiceLineIds AS j
    UNION ALL
    SELECT DISTINCT 'Purchasing.SupplierReturn', j.Id FROM @ReturnLineIds AS j;

    IF @Lock = 1
    BEGIN
        DECLARE @Locked int;
        SELECT @Locked = COUNT(*)
        FROM purch.SupplierInvoice AS i WITH (UPDLOCK, HOLDLOCK)
        WHERE i.CompanyId = @CompanyId
          AND i.Id IN (SELECT l.InvoiceId FROM @Source AS s JOIN purch.SupplierInvoiceLine AS l ON l.Id = s.SourceLineId
                       WHERE s.SourceDocumentType = 'Purchasing.SupplierInvoice');
        SELECT @Locked = COUNT(*)
        FROM purch.GoodsReceipt AS g WITH (UPDLOCK, HOLDLOCK)
        WHERE g.CompanyId = @CompanyId
          AND g.Id IN (SELECT gl.ReceiptId FROM @Source AS s JOIN purch.SupplierReturnLine AS rl ON rl.Id = s.SourceLineId
                       JOIN purch.GoodsReceiptLine AS gl ON gl.Id = rl.SourceReceiptLineId
                       WHERE s.SourceDocumentType = 'Purchasing.SupplierReturn');
    END;

    SELECT s.SourceDocumentType, s.SourceLineId, i.Id AS DocumentId, COALESCE(i.Number, i.SupplierDocNo) AS DocumentNumber, i.[Status] AS DocumentStatus, l.LineNumber,
           ABS(l.QtyBase) AS QtyBase,
           CASE WHEN l.SourceDocumentType = 'Purchasing.GoodsReceipt' THEN l.SourceLineId END AS ReceiptLineId,
           CAST(0 AS decimal(19,6)) AS ReceivedQtyBase,
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d
                   WHERE l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = l.SourceLineId
                     AND d.ConsumptionGroup = 'INVOICE' AND d.CompanyId = @CompanyId AND d.DestDocumentType = 'Purchasing.SupplierInvoice' AND d.DestDocumentId = i.Id
                     AND d.DestLineId = l.Id AND d.State = 2), 0) AS LinkedQtyBase,
           ISNULL((SELECT SUM(ABS(nl.QtyBase)) FROM purch.SupplierInvoiceLine AS nl
                   JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
                   WHERE nl.SourceDocumentType = 'Purchasing.SupplierInvoice' AND nl.SourceLineId = l.Id AND n.CompanyId = @CompanyId AND n.DocKind = 3
                     AND n.IsInternalReversal = 0 AND n.[Status] = 3 AND (@ExcludeId IS NULL OR n.Id <> @ExcludeId)), 0) AS CreditedQtyBase,
           ISNULL((SELECT SUM(ABS(x.QtyBase)) FROM purch.SupplierReturnLine AS x
                   JOIN purch.SupplierReturn AS xr ON xr.Id = x.ReturnId
                   WHERE l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND x.SourceReceiptLineId = l.SourceLineId AND xr.CompanyId = @CompanyId AND xr.[Status] = 3), 0)
               AS ReturnedQtyBase,
           l.ReceiptVatAmountRon, l.ReceiptNetAmountRon,
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d
                   WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceLineId = l.Id
                     AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.ConsumptionGroup = 'RECEIVE' AND d.State IN (1, 2)), 0) AS ReceivedAfterQtyBase
    FROM @Source AS s
    JOIN purch.SupplierInvoiceLine AS l ON s.SourceDocumentType = 'Purchasing.SupplierInvoice' AND l.Id = s.SourceLineId
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId AND i.CompanyId = @CompanyId
    UNION ALL
    SELECT s.SourceDocumentType, s.SourceLineId, r.Id, r.Number, r.[Status], rl.LineNumber, ABS(rl.QtyBase), rl.SourceReceiptLineId,
           ISNULL(gl.AcceptedQtyBase, 0),
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d
                   WHERE d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = gl.Id AND d.ConsumptionGroup = 'INVOICE' AND d.CompanyId = @CompanyId
                     AND d.DestDocumentType = 'Purchasing.SupplierInvoice' AND d.State = 2), 0)
           + ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d
                     WHERE d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.DestDocumentId = gl.ReceiptId AND d.DestLineId = gl.Id AND d.CompanyId = @CompanyId
                       AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2), 0),
           ISNULL((SELECT SUM(ABS(nl.QtyBase)) FROM purch.SupplierReturnLine AS x
                   JOIN purch.SupplierInvoiceLine AS nl ON nl.SourceDocumentType = 'Purchasing.SupplierReturn' AND nl.SourceLineId = x.Id
                   JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
                   WHERE x.SourceReceiptLineId = gl.Id AND n.CompanyId = @CompanyId AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] = 3
                     AND (@ExcludeId IS NULL OR n.Id <> @ExcludeId)), 0),
           ISNULL((SELECT SUM(ABS(x.QtyBase)) FROM purch.SupplierReturnLine AS x
                   JOIN purch.SupplierReturn AS xr ON xr.Id = x.ReturnId
                   WHERE x.SourceReceiptLineId = gl.Id AND xr.CompanyId = @CompanyId AND xr.[Status] = 3), 0),
           CAST(0 AS decimal(19,4)), CAST(0 AS decimal(19,4)), CAST(0 AS decimal(19,6))
    FROM @Source AS s
    JOIN purch.SupplierReturnLine AS rl ON s.SourceDocumentType = 'Purchasing.SupplierReturn' AND rl.Id = s.SourceLineId
    JOIN purch.SupplierReturn AS r ON r.Id = rl.ReturnId AND r.CompanyId = @CompanyId
    LEFT JOIN purch.GoodsReceiptLine AS gl ON gl.Id = rl.SourceReceiptLineId;
END;
