CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Source
    @CompanyId   int,
    @Mode        tinyint,
    @Ids         nvarchar(max) = NULL,
    @Statuses    nvarchar(max) = NULL,
    @PartnerId   int = NULL,
    @WarehouseId int = NULL,
    @CurrencyCode char(3) = NULL
AS
BEGIN
    -- Comanda ca document sursa pentru legaturi (02.04, A3 6; ILinkableDocumentSource din Nucleu 3.6.2). @Mode 1: documentele cu disponibil pentru asistentul
    -- de generare (starile din @Statuses, furnizorul, gestiunea si moneda ca filtre); @Mode 2: liniile documentelor din @Ids (JSON), cu starea documentului si
    -- cantitatea de baza a liniei, doar din firma data. 3: cate comenzi folosesc o tranzactie (@Ids = un singur identificator de tranzactie).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT o.Id AS DocumentId, o.Number, o.DocDate, o.[Status], o.PartnerId, p.Name AS PartnerName, o.CurrencyCode
        FROM purch.PurchaseOrder AS o JOIN core.Partner AS p ON p.Id = o.PartnerId
        WHERE o.CompanyId = @CompanyId AND o.Number IS NOT NULL
          AND (@Statuses IS NULL OR o.[Status] IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
          AND (@PartnerId IS NULL OR o.PartnerId = @PartnerId) AND (@WarehouseId IS NULL OR o.DeliveryWarehouseId IS NULL OR o.DeliveryWarehouseId = @WarehouseId)
          AND (@CurrencyCode IS NULL OR o.CurrencyCode = @CurrencyCode)
          AND EXISTS (SELECT 1 FROM purch.PurchaseOrderLine AS l WHERE l.OrderId = o.Id AND l.IsClosed = 0)
        ORDER BY o.DocDate DESC, o.Id DESC;
    ELSE IF @Mode = 2
        SELECT o.Id AS DocumentId, l.Id AS LineId, o.[Status] AS DocumentStatus, l.QtyBase AS Qty, v.Code + N' · ' + v.Name AS Label, u.Code AS Unit
        FROM purch.PurchaseOrder AS o
        JOIN purch.PurchaseOrderLine AS l ON l.OrderId = o.Id
        JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
        WHERE o.CompanyId = @CompanyId AND o.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids))
        ORDER BY o.Id, l.LineNumber;
    ELSE
        SELECT COUNT(*) AS Total FROM purch.PurchaseOrder WHERE TransactionTypeId = TRY_CAST(@Ids AS int);
END;
