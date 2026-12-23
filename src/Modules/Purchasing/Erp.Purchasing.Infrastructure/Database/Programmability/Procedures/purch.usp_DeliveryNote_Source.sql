CREATE OR ALTER PROCEDURE purch.usp_DeliveryNote_Source
    @CompanyId   int,
    @Mode        tinyint,
    @Ids         core.BigIdList READONLY,
    @Statuses    core.IdList READONLY,
    @PartnerId   int = NULL,
    @WarehouseId int = NULL,
    @TransactionTypeId int = NULL
AS
BEGIN
    -- Avizul ca document sursa pentru legaturi (02.04, A4 6; ILinkableDocumentSource din Nucleu 3.6.2): NIR-ul il consuma pe linie (QtyBase, grupul RECEIVE).
    -- @Mode 1: avizele cu disponibil pentru asistentul de generare (starile din @Statuses, furnizorul si gestiunea ca filtre); @Mode 2: liniile avizelor din
    -- @Ids (core.BigIdList), cu starea documentului si cantitatea de baza a liniei, doar din firma data. 3: cate avize folosesc tranzactia @TransactionTypeId.
    -- @Statuses (core.IdList, valorile starii) e mereu filtru: lista goala = niciun document (apelantul trimite starile permise de tranzactie, niciodata „fara filtru”).
    -- Cifrele (SP-29): procedura nu compara stari cu cifre; starile avizului (SupplierDeliveryNote.Status) din @Statuses: 1 Sosit, 2 In receptie, 3 Receptionat, 9 Anulat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT n.Id AS DocumentId, n.Number, CAST(n.SupplierDocDate AS date) AS DocDate, n.[Status], n.PartnerId, p.Name AS PartnerName, CAST(NULL AS char(3)) AS CurrencyCode
        FROM purch.SupplierDeliveryNote AS n JOIN core.Partner AS p ON p.Id = n.PartnerId
        WHERE n.CompanyId = @CompanyId
          AND n.[Status] IN (SELECT CONVERT(tinyint, s.Id) FROM @Statuses AS s)
          AND (@PartnerId IS NULL OR n.PartnerId = @PartnerId) AND (@WarehouseId IS NULL OR n.WarehouseId = @WarehouseId)
        ORDER BY n.ArrivedAt DESC, n.Id DESC;
    ELSE IF @Mode = 2
        SELECT n.Id AS DocumentId, l.Id AS LineId, n.[Status] AS DocumentStatus, l.QtyBase AS Qty, v.Code + N' · ' + v.Name AS Label, u.Code AS Unit
        FROM purch.SupplierDeliveryNote AS n
        JOIN purch.SupplierDeliveryNoteLine AS l ON l.NoteId = n.Id
        JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
        WHERE n.CompanyId = @CompanyId AND n.Id IN (SELECT i.Id FROM @Ids AS i)
        ORDER BY n.Id, l.LineNumber;
    ELSE
        SELECT COUNT(*) AS Total FROM purch.SupplierDeliveryNote WHERE TransactionTypeId = @TransactionTypeId;
END;
