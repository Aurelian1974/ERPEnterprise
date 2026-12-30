CREATE OR ALTER PROCEDURE purch.usp_SupplierReturn_Source
    @CompanyId    int,
    @Mode         tinyint,
    @Ids          core.BigIdList READONLY,
    @Statuses     core.IdList READONLY,
    @PartnerId    int = NULL,
    @WarehouseId  int = NULL,
    @CurrencyCode char(3) = NULL,
    @TransactionTypeId int = NULL
AS
BEGIN
    -- Returul ca document sursa (02.04, A4 4.11 pasul 5; Nucleu 3.6.2): factura de stornare FS-RT (A5) il consuma pe linie, in cantitate de baza (grupul CREDIT).
    -- @Mode 1: retururile numerotate care asteapta factura de stornare; 2: liniile retururilor din @Ids (core.BigIdList), doar din firma data; 3: cate retururi folosesc tranzactia
    -- @TransactionTypeId. @Statuses (core.IdList, valorile starii) e mereu filtru: lista goala = niciun document (apelantul trimite starile permise de tranzactie,
    -- niciodata „fara filtru”). Stornarea unui retur nu e niciodata sursa: nu asteapta factura
    -- (ExpectCreditNote = 0, @Mode 1), iar liniile ei se sar dupa ReversalOfId (@Mode 2). Cifrele (SP-29): procedura nu compara stari cu cifre; starile returului (SupplierReturn.Status) din @Statuses: 1 Ciorna, 3 Validat,
    -- 4 Stornat, 9 Anulat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT r.Id AS DocumentId, r.Number, r.ReturnDate AS DocDate, r.[Status], r.PartnerId, p.Name AS PartnerName, r.CurrencyCode
        FROM purch.SupplierReturn AS r JOIN core.Partner AS p ON p.Id = r.PartnerId
        WHERE r.CompanyId = @CompanyId AND r.Number IS NOT NULL AND r.ExpectCreditNote = 1
          AND r.[Status] IN (SELECT CONVERT(tinyint, s.Id) FROM @Statuses AS s)
          AND (@PartnerId IS NULL OR r.PartnerId = @PartnerId) AND (@WarehouseId IS NULL OR r.WarehouseId = @WarehouseId)
          AND (@CurrencyCode IS NULL OR r.CurrencyCode = @CurrencyCode)
        ORDER BY r.ReturnDate DESC, r.Id DESC;
    ELSE IF @Mode = 2
        SELECT r.Id AS DocumentId, l.Id AS LineId, r.[Status] AS DocumentStatus, l.QtyBase AS Qty, v.Code + N' · ' + v.Name AS Label, u.Code AS Unit
        FROM purch.SupplierReturn AS r
        JOIN purch.SupplierReturnLine AS l ON l.ReturnId = r.Id
        JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
        WHERE r.CompanyId = @CompanyId AND r.ReversalOfId IS NULL AND r.Id IN (SELECT i.Id FROM @Ids AS i)
        ORDER BY r.Id, l.LineNumber;
    ELSE
        SELECT COUNT(*) AS Total FROM purch.SupplierReturn WHERE TransactionTypeId = @TransactionTypeId;
END;
