CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_SourcesValidated
    @CompanyId int,
    @InvoiceId bigint
AS
BEGIN
    -- Trasabilitatea facturii de furnizor la validare (02.04, A5 4.8; hotarat la R148, 23.12.2026): 1 numai daca factura firmei are cel putin o linie si
    -- fiecare linie are ca sursa un document anterior validat, cu starea citita acum din tabelul sursei; altfel 0. Cu 1, factura se valideaza si de la un
    -- furnizor blocat (in firma sau pe fisa partenerului).
    -- Sursa liniei care poate fi validata: SourceDocumentType = 'Purchasing.GoodsReceipt' (linia NIR-ului), cu SourceLineId; linia de regularizare a avansului
    -- nu are tip de sursa, ci AdvanceInvoiceId (factura de avans). Linia fara niciuna dintre ele („manuala”) nu are document anterior.
    -- Linia din comanda (SourceDocumentType = 'Purchasing.PurchaseOrder') nu e sursa validata, oricare ar fi starea comenzii (hotarat la R203, 23.12.2026):
    -- comanda nu e document de livrare; fara NIR, marfa nu e receptionata, deci factura din comanda (FF-CF, FF-REC) ramane refuzata de la furnizorul blocat.
    -- Starile sursei care conteaza ca „validat”:
    --   NIR (purch.GoodsReceipt.Status): 3 Validat; nu si 1 Ciorna, 2 In numarare, 4 Stornat, 9 Anulat;
    --   factura de avans (purch.SupplierInvoice.Status): 3 Validata; nu si 1 Ciorna, 2 In aprobare, 4 Stornata intern, 9 Anulata.
    -- Fiecare sursa se verifica si ea pe firma (SP-25).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(CASE
        WHEN EXISTS (SELECT 1 FROM purch.SupplierInvoice AS i JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = i.Id
                     WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId)
         AND NOT EXISTS (
            SELECT 1
            FROM purch.SupplierInvoice AS i
            JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = i.Id
            WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId
              AND NOT (
                    (l.SourceDocumentType = 'Purchasing.GoodsReceipt'
                     AND EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rl JOIN purch.GoodsReceipt AS r ON r.Id = rl.ReceiptId
                                 WHERE rl.Id = l.SourceLineId AND r.CompanyId = @CompanyId AND r.[Status] = 3))
                 OR (l.SourceDocumentType IS NULL AND l.AdvanceInvoiceId IS NOT NULL
                     AND EXISTS (SELECT 1 FROM purch.SupplierInvoice AS a
                                 WHERE a.Id = l.AdvanceInvoiceId AND a.CompanyId = @CompanyId AND a.[Status] = 3))))
        THEN 1 ELSE 0 END AS bit);
END;
