CREATE OR ALTER PROCEDURE purch.usp_DeliveryNote_Source
    @CompanyId   int,
    @Mode        tinyint,
    @Ids         nvarchar(max) = NULL,
    @Statuses    nvarchar(max) = NULL,
    @PartnerId   int = NULL,
    @WarehouseId int = NULL
AS
BEGIN
    -- Avizul ca document sursa pentru legaturi (02.04, A4 6; ILinkableDocumentSource din Nucleu 3.6.2): NIR-ul il consuma pe linie (QtyBase, grupul RECEIVE).
    -- @Mode 1: avizele cu disponibil pentru asistentul de generare (starile din @Statuses, furnizorul si gestiunea ca filtre); @Mode 2: liniile avizelor din
    -- @Ids (JSON), cu starea documentului si cantitatea de baza a liniei, doar din firma data. 3: cate avize folosesc o tranzactie (@Ids = identificatorul ei).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT n.Id AS DocumentId, n.Number, CAST(n.SupplierDocDate AS date) AS DocDate, n.[Status], n.PartnerId, p.Name AS PartnerName, CAST(NULL AS char(3)) AS CurrencyCode
        FROM purch.SupplierDeliveryNote AS n JOIN core.Partner AS p ON p.Id = n.PartnerId
        WHERE n.CompanyId = @CompanyId
          AND (@Statuses IS NULL OR n.[Status] IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
          AND (@PartnerId IS NULL OR n.PartnerId = @PartnerId) AND (@WarehouseId IS NULL OR n.WarehouseId = @WarehouseId)
        ORDER BY n.ArrivedAt DESC, n.Id DESC;
    ELSE IF @Mode = 2
        SELECT n.Id AS DocumentId, l.Id AS LineId, n.[Status] AS DocumentStatus, l.QtyBase AS Qty, v.Code + N' · ' + v.Name AS Label, u.Code AS Unit
        FROM purch.SupplierDeliveryNote AS n
        JOIN purch.SupplierDeliveryNoteLine AS l ON l.NoteId = n.Id
        JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
        WHERE n.CompanyId = @CompanyId AND n.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids))
        ORDER BY n.Id, l.LineNumber;
    ELSE
        SELECT COUNT(*) AS Total FROM purch.SupplierDeliveryNote WHERE TransactionTypeId = TRY_CAST(@Ids AS int);
END;
