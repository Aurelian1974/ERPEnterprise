-- Achizitii, stornarea returului la furnizor (02.04, A4 4.11, A5 4.11; R216). Stornarea e un retur nou, validat, cu numar din seria RT si ReversalOfId spre original;
-- originalul trece in starea 4 (stornat). Liniile stornarii pastreaza numarul liniei si cantitatile pozitive ale originalului, dar nu si linia de NIR: marfa returnata,
-- creditata si nefacturata se socoteste numai din returul original, dupa starea lui.
-- InvoicedQtyBase = cat din linie s-a contat ca marfa deja facturata (fara TVA pe 4428), InvoiceId = factura acelei marfi; se completeaza la validare. NULL = ciorna,
-- linie fara NIR, stornare sau retur validat inainte de R216: cele vechi nu se completeaza, fiindca legaturile de azi pot fi altele decat la validare.
ALTER TABLE purch.SupplierReturn ADD
    ReversalOfId bigint NULL CONSTRAINT FK_SupplierReturn_ReversalOf REFERENCES purch.SupplierReturn (Id);
ALTER TABLE purch.SupplierReturnLine ADD
    InvoicedQtyBase decimal(19,6) NULL,
    InvoiceId       bigint        NULL CONSTRAINT FK_SupplierReturnLine_Invoice REFERENCES purch.SupplierInvoice (Id);
GO
ALTER TABLE purch.SupplierReturnLine ADD
    CONSTRAINT CK_SupplierReturnLine_Invoiced CHECK ((InvoicedQtyBase IS NULL AND InvoiceId IS NULL)
        OR (InvoicedQtyBase IS NOT NULL AND InvoicedQtyBase BETWEEN 0 AND QtyBase AND (InvoiceId IS NULL OR InvoicedQtyBase > 0)));
CREATE UNIQUE INDEX UX_SupplierReturn_ReversalOf ON purch.SupplierReturn (ReversalOfId) WHERE ReversalOfId IS NOT NULL;
CREATE INDEX IX_SupplierReturnLine_Invoice ON purch.SupplierReturnLine (InvoiceId) INCLUDE (ReturnId, SourceReceiptLineId, InvoicedQtyBase) WHERE InvoiceId IS NOT NULL;
GO
-- Factura din care scade linia unei note de credit, aleasa la validarea notei (A5 4.11; R160, R216) si pastrata, ca notele si stornarile de dupa sa socoteasca pe
-- fiecare factura ce i s-a creditat. NULL = linie care nu e a unei note, nota in ciorna, nota fara factura sau validata inainte de R216.
ALTER TABLE purch.SupplierInvoiceLine ADD
    CreditedInvoiceId bigint NULL CONSTRAINT FK_SupplierInvoiceLine_CreditedInvoice REFERENCES purch.SupplierInvoice (Id);
GO
CREATE INDEX IX_SupplierInvoiceLine_CreditedInvoice ON purch.SupplierInvoiceLine (CreditedInvoiceId) INCLUDE (InvoiceId, SourceDocumentType, SourceLineId, QtyBase)
    WHERE CreditedInvoiceId IS NOT NULL;
-- Marfa careia i se alege factura (purch.fn_ReturnedGoodsInvoices): linia de retur sau a notei din retur, linia de NIR, cantitatea si, la nota, factura si cantitatea
-- pastrate pe linia returului (NULL si 0 daca returul nu le are).
CREATE TYPE purch.ReturnedGoodsList AS TABLE (
    LineId          bigint        NOT NULL PRIMARY KEY,
    ReceiptLineId   bigint        NOT NULL,
    Qty             decimal(19,6) NOT NULL,
    KeptInvoiceId   bigint        NULL,
    KeptQty         decimal(19,6) NOT NULL);
