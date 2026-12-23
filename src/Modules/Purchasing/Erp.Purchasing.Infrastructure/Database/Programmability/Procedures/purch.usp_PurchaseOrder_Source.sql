CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Source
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
    -- Comanda ca document sursa pentru legaturi (02.04, A3 6; ILinkableDocumentSource din Nucleu 3.6.2). @Mode 1: documentele cu disponibil pentru asistentul
    -- de generare (starile din @Statuses, furnizorul, gestiunea si moneda ca filtre); @Mode 2: liniile documentelor din @Ids (core.BigIdList), cu starea documentului si
    -- cantitatea de baza a liniei, doar din firma data. 3: cate comenzi folosesc tranzactia @TransactionTypeId.
    -- @Statuses (core.IdList, valorile starii) e mereu filtru: lista goala = niciun document (apelantul trimite starile permise de tranzactie, niciodata „fara filtru”).
    -- Cifrele (SP-29): procedura nu compara stari cu cifre; starile comenzii (PurchaseOrder.Status) din @Statuses: 1 Ciorna, 2 In aprobare, 3 Confirmata, 4 Inchisa,
    -- 5 Aprobata, 6 Trimisa, 9 Anulata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT o.Id AS DocumentId, o.Number, o.DocDate, o.[Status], o.PartnerId, p.Name AS PartnerName, o.CurrencyCode
        FROM purch.PurchaseOrder AS o JOIN core.Partner AS p ON p.Id = o.PartnerId
        WHERE o.CompanyId = @CompanyId AND o.Number IS NOT NULL
          AND o.[Status] IN (SELECT CONVERT(tinyint, s.Id) FROM @Statuses AS s)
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
        WHERE o.CompanyId = @CompanyId AND o.Id IN (SELECT i.Id FROM @Ids AS i)
        ORDER BY o.Id, l.LineNumber;
    ELSE
        SELECT COUNT(*) AS Total FROM purch.PurchaseOrder WHERE TransactionTypeId = @TransactionTypeId;
END;
