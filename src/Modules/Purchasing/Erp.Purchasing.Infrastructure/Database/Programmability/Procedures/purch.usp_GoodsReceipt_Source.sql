CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Source
    @CompanyId   int,
    @Mode        tinyint,
    @Ids         core.BigIdList READONLY,
    @Statuses    core.IdList READONLY,
    @PartnerId   int = NULL,
    @WarehouseId int = NULL,
    @CurrencyCode char(3) = NULL,
    @TransactionTypeId int = NULL
AS
BEGIN
    -- NIR-ul ca document sursa pentru legaturi (02.04, A4 6; ILinkableDocumentSource din Nucleu 3.6.2): factura (A5), returul (A4.3) si costurile de achizitie (A6) il
    -- consuma pe linie, in cantitate acceptata de baza. @Mode 1: NIR-urile cu disponibil pentru asistentul de generare; @Mode 2: liniile NIR-urilor din @Ids (core.BigIdList) cu
    -- starea documentului si AcceptedQtyBase (zero pe liniile stornate si pe NIR-ul de stornare, A4 4.10), doar din firma data; 3: cate NIR-uri folosesc tranzactia @TransactionTypeId.
    -- InvoicedBefore: cat din linia de NIR era facturat inaintea receptiei (NIR-ul facut din factura): grupul INVOICE are numai restul, ca marfa sa nu se factureze de doua
    -- ori; dupa nota „se refactureaza” sau dupa stornarea interna a facturii e 0, iar linia se factureaza toata (R218).
    -- @Statuses (core.IdList, valorile starii) e mereu filtru: lista goala = niciun document (apelantul trimite starile permise de tranzactie, niciodata „fara filtru”).
    -- Cifrele (SP-29): procedura nu compara stari cu cifre; starile NIR-ului (GoodsReceipt.Status) din @Statuses: 1 Ciorna, 2 In numarare, 3 Validat, 4 Stornat, 9 Anulat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT r.Id AS DocumentId, r.Number, r.ReceiptDate AS DocDate, r.[Status], r.PartnerId, p.Name AS PartnerName, r.CurrencyCode
        FROM purch.GoodsReceipt AS r JOIN core.Partner AS p ON p.Id = r.PartnerId
        WHERE r.CompanyId = @CompanyId AND r.Number IS NOT NULL AND r.IsReversal = 0
          AND r.[Status] IN (SELECT CONVERT(tinyint, s.Id) FROM @Statuses AS s)
          AND (@PartnerId IS NULL OR r.PartnerId = @PartnerId) AND (@WarehouseId IS NULL OR r.WarehouseId = @WarehouseId)
          AND (@CurrencyCode IS NULL OR r.CurrencyCode = @CurrencyCode)
          AND EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS l WHERE l.ReceiptId = r.Id AND l.AcceptedQty > 0
                      AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS x WHERE x.ReversalOfLineId = l.Id))
        ORDER BY r.ReceiptDate DESC, r.Id DESC;
    ELSE IF @Mode = 2
        SELECT r.Id AS DocumentId, l.Id AS LineId, r.[Status] AS DocumentStatus, CASE WHEN r.IsReversal = 1 OR EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS x WHERE x.ReversalOfLineId = l.Id) THEN CAST(0 AS decimal(19,6)) ELSE l.AcceptedQtyBase END AS Qty, v.Code + N' · ' + v.Name AS Label, u.Code AS Unit,
               b.CoveredQty AS InvoicedBefore
        FROM purch.GoodsReceipt AS r
        JOIN purch.GoodsReceiptLine AS l ON l.ReceiptId = r.Id
        JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
        CROSS APPLY purch.fn_ReceiptLineInvoicedBefore(@CompanyId, l.Id) AS b
        WHERE r.CompanyId = @CompanyId AND r.Id IN (SELECT i.Id FROM @Ids AS i)
        ORDER BY r.Id, l.LineNumber;
    ELSE
        SELECT COUNT(*) AS Total FROM purch.GoodsReceipt WHERE TransactionTypeId = @TransactionTypeId;
END;
