CREATE OR ALTER PROCEDURE purch.usp_PurchaseDocument_Lock
    @CompanyId    int,
    @DocumentType varchar(40),
    @DocumentId   bigint,
    @WithOrders   bit = 0
AS
BEGIN
    -- Blocarea documentelor atinse de validarea sau de stornarea unui document (02.04, A5 4.11; R210): se ia la inceputul comenzii, in tranzactia ei, inaintea
    -- primei citiri si inaintea setarilor si a seriei, ca documentul si cantitatile surselor (facturat, returnat, creditat) sa ramana neschimbate pana la commit.
    -- O folosesc salvarea ciornei, validarea si stornarea facturii sau a notei de credit, decizia pe o diferenta a facturii (R217), validarea si stornarea returului si
    -- stornarea NIR-ului; ordinea e aceeasi in toate:
    -- ciorna proprie, apoi documentele sursa in ordinea cheilor (core.usp_DocumentLink_Lock, aceeasi blocare ca la consumul, reactivarea si inchiderea liniilor),
    -- apoi restul, inclusiv numarul documentului furnizorului (UX_SupplierInvoice_SupplierDoc), a carui verificare blocheaza si numarul vecin.
    -- @DocumentType: 'Purchasing.SupplierInvoice' = orice rand din purch.SupplierInvoice (factura, avans, nota de credit), 'Purchasing.SupplierReturn' = returul,
    -- 'Purchasing.GoodsReceipt' = NIR-ul. Se blocheaza:
    --   - randul documentului, daca e ciorna: salvarea si anularea lui asteapta (ele blocheaza intai acelasi rand). Documentul validat e el insusi sursa: randul lui
    --     se blocheaza mai tarziu, in procedura de scriere, dupa blocarea surselor;
    --   - documentul insusi, NIR-urile, facturile (si avansurile regularizate) si retururile din care vin liniile lui;
    --   - NIR-urile din spatele liniilor de factura sau de retur creditate si cele facute din factura insasi sau din linia de factura creditata (factura sosita
    --     inaintea marfii), ca nota din factura, cea din retur, returul si stornarea facturii pe aceeasi marfa sa se astepte; la fel NIR-urile eliberate de nota
    --     „se refactureaza” insasi, pe care stornarea ei le leaga la loc (R218);
    --   - comenzile surse, numai cu @WithOrders = 1 (salvarea ciornei, care le consuma din nou). La validare consumul lor e deja verificat.
    -- Documentul lipsa sau al altei firme nu blocheaza nimic; il refuza handlerul.
    -- Fara tranzactie: 50028; asteptarea depasita: 50006.
    -- Cifrele: SupplierInvoice.[Status] 1 = ciorna, 2 = in aprobare; SupplierInvoice.DocKind 3 = nota de credit; SupplierReturn.[Status] 1 = ciorna;
    -- core.DocumentLink.State 0 = legatura inactiva, 1 = in ciorna, 2 = activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Sources core.SourceDocumentList;
    DECLARE @Status tinyint;

    IF @DocumentType = 'Purchasing.SupplierInvoice'
    BEGIN
        SELECT @Status = [Status] FROM purch.SupplierInvoice WHERE Id = @DocumentId AND CompanyId = @CompanyId;
        IF @Status IN (1, 2)
            SELECT @Status = [Status] FROM purch.SupplierInvoice WITH (UPDLOCK) WHERE Id = @DocumentId AND CompanyId = @CompanyId;

        WITH Line AS (
            SELECT l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.AdvanceInvoiceId
            FROM purch.SupplierInvoice AS i
            JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = i.Id
            WHERE i.Id = @DocumentId AND i.CompanyId = @CompanyId)
        INSERT INTO @Sources (SourceDocumentType, SourceDocumentId)
        SELECT CASE WHEN i.DocKind = 3 THEN 'Purchasing.SupplierCreditNote' ELSE 'Purchasing.SupplierInvoice' END, i.Id
        FROM purch.SupplierInvoice AS i WHERE i.Id = @DocumentId AND i.CompanyId = @CompanyId
        UNION
        SELECT l.SourceDocumentType, l.SourceDocumentId FROM Line AS l
        WHERE l.SourceDocumentId IS NOT NULL
          AND (l.SourceDocumentType IN ('Purchasing.GoodsReceipt', 'Purchasing.SupplierInvoice', 'Purchasing.SupplierReturn')
               OR (@WithOrders = 1 AND l.SourceDocumentType = 'Purchasing.PurchaseOrder'))
        UNION
        SELECT 'Purchasing.SupplierInvoice', l.AdvanceInvoiceId FROM Line AS l WHERE l.AdvanceInvoiceId IS NOT NULL
        UNION
        SELECT 'Purchasing.GoodsReceipt', s.SourceDocumentId
        FROM Line AS l JOIN purch.SupplierInvoiceLine AS s ON s.Id = l.SourceLineId
        WHERE l.SourceDocumentType = 'Purchasing.SupplierInvoice' AND s.SourceDocumentType = 'Purchasing.GoodsReceipt' AND s.SourceDocumentId IS NOT NULL
        UNION
        SELECT 'Purchasing.GoodsReceipt', d.DestDocumentId
        FROM Line AS l
        JOIN core.DocumentLink AS d ON d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceLineId = l.SourceLineId AND d.ConsumptionGroup = 'RECEIVE'
        WHERE l.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.CompanyId = @CompanyId AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.State IN (1, 2)
        UNION
        SELECT 'Purchasing.GoodsReceipt', d.DestDocumentId
        FROM core.DocumentLink AS d
        WHERE d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceDocumentId = @DocumentId AND d.ConsumptionGroup = 'RECEIVE' AND d.CompanyId = @CompanyId
          AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.State IN (1, 2)
        UNION
        SELECT 'Purchasing.GoodsReceipt', d.DestDocumentId
        FROM core.DocumentLink AS d
        WHERE d.CompanyId = @CompanyId AND d.DeactivatedByDocumentType = 'Purchasing.SupplierCreditNote' AND d.DeactivatedByDocumentId = @DocumentId
          AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.State = 0
        UNION
        SELECT 'Purchasing.GoodsReceipt', gl.ReceiptId
        FROM Line AS l
        JOIN purch.SupplierReturnLine AS rl ON rl.Id = l.SourceLineId
        JOIN purch.GoodsReceiptLine AS gl ON gl.Id = rl.SourceReceiptLineId
        WHERE l.SourceDocumentType = 'Purchasing.SupplierReturn';
    END
    ELSE IF @DocumentType = 'Purchasing.SupplierReturn'
    BEGIN
        SELECT @Status = [Status] FROM purch.SupplierReturn WHERE Id = @DocumentId AND CompanyId = @CompanyId;
        IF @Status = 1
            SELECT @Status = [Status] FROM purch.SupplierReturn WITH (UPDLOCK) WHERE Id = @DocumentId AND CompanyId = @CompanyId;

        INSERT INTO @Sources (SourceDocumentType, SourceDocumentId)
        SELECT 'Purchasing.SupplierReturn', r.Id FROM purch.SupplierReturn AS r WHERE r.Id = @DocumentId AND r.CompanyId = @CompanyId
        UNION
        SELECT 'Purchasing.GoodsReceipt', gl.ReceiptId
        FROM purch.SupplierReturn AS r
        JOIN purch.SupplierReturnLine AS rl ON rl.ReturnId = r.Id
        JOIN purch.GoodsReceiptLine AS gl ON gl.Id = rl.SourceReceiptLineId
        WHERE r.Id = @DocumentId AND r.CompanyId = @CompanyId;
    END
    ELSE IF @DocumentType = 'Purchasing.GoodsReceipt'
        INSERT INTO @Sources (SourceDocumentType, SourceDocumentId)
        SELECT 'Purchasing.GoodsReceipt', g.Id FROM purch.GoodsReceipt AS g WHERE g.Id = @DocumentId AND g.CompanyId = @CompanyId;

    EXEC core.usp_DocumentLink_Lock @Sources = @Sources;
END;
