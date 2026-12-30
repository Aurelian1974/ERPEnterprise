CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_CreditedInvoices
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Factura din care scade fiecare linie a notei de credit @Id (02.04, A5 4.11; R160, R215, R216), aleasa la validarea ei, pastrata pe linie (CreditedInvoiceId) si
    -- intoarsa: la nota din factura (FS-FF, reducerea de pret), factura liniei; la nota din retur (FS-RT), dupa purch.fn_ReturnedGoodsInvoices: factura pastrata pe
    -- linia returului la validarea lui, iar pentru returul contat ca nefacturat sau validat inainte de R216, factura marfii de azi, dupa legaturile active ale liniei
    -- de NIR.
    -- Linia fara factura (manuala sau din returul fara NIR) ramane goala si lipseste din rezultat. Doar din firma data.
    -- Alegerea tine cat tranzactia validarii (sursele sunt blocate de purch.usp_PurchaseDocument_Lock); fara tranzactie: 53016 (SP-03).
    -- Cifrele: SupplierInvoice.[Status] 1 = ciorna, 2 = in aprobare, 3 = validata; nota validata isi pastreaza alegerea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 53016, N'purch.usp_SupplierInvoice_CreditedInvoices se apelează doar în tranzacție.', 1;

    DECLARE @Goods purch.ReturnedGoodsList;
    INSERT INTO @Goods (LineId, ReceiptLineId, Qty, KeptInvoiceId, KeptQty)
    SELECT l.Id, rl.SourceReceiptLineId, ABS(l.QtyBase), rl.InvoiceId, ISNULL(rl.InvoicedQtyBase, 0)
    FROM purch.SupplierInvoice AS n
    JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = n.Id
    JOIN purch.SupplierReturnLine AS rl ON rl.Id = l.SourceLineId
    JOIN purch.SupplierReturn AS r ON r.Id = rl.ReturnId AND r.CompanyId = @CompanyId
    WHERE n.Id = @Id AND n.CompanyId = @CompanyId AND n.[Status] IN (1, 2) AND l.SourceDocumentType = 'Purchasing.SupplierReturn' AND rl.SourceReceiptLineId IS NOT NULL;

    DECLARE @Credited TABLE (LineId bigint NOT NULL PRIMARY KEY, InvoiceId bigint NOT NULL);
    INSERT INTO @Credited (LineId, InvoiceId)
    SELECT f.LineId, f.InvoiceId FROM purch.fn_ReturnedGoodsInvoices(@CompanyId, @Goods) AS f WHERE f.InvoiceId IS NOT NULL
    UNION ALL
    SELECT l.Id, s.Id
    FROM purch.SupplierInvoice AS n
    JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = n.Id
    JOIN purch.SupplierInvoice AS s ON s.Id = l.SourceDocumentId AND s.CompanyId = @CompanyId
    WHERE n.Id = @Id AND n.CompanyId = @CompanyId AND n.[Status] IN (1, 2) AND l.SourceDocumentType = 'Purchasing.SupplierInvoice';

    -- Liniile se cauta dupa cheie, ca scrierea sa nu astepte dupa liniile altor facturi.
    UPDATE l
    SET CreditedInvoiceId = c.InvoiceId
    FROM @Credited AS c
    INNER LOOP JOIN purch.SupplierInvoiceLine AS l WITH (FORCESEEK (PK_SupplierInvoiceLine (Id))) ON l.Id = c.LineId;

    SELECT l.Id AS LineId, l.CreditedInvoiceId AS InvoiceId
    FROM purch.SupplierInvoice AS n
    JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = n.Id
    WHERE n.Id = @Id AND n.CompanyId = @CompanyId AND l.CreditedInvoiceId IS NOT NULL;
END;
