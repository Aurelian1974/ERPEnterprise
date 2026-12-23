CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_Source
    @CompanyId int,
    @Kind      tinyint,
    @Ids       core.BigIdList READONLY
AS
BEGIN
    -- Referatele si necesarele ca surse de legaturi (Nucleu 3.6, ILinkableDocumentSource), in UM de baza. Kind 1: liniile referatelor (cantitatea aprobata);
    -- 2: liniile de necesar de comandat (cantitatea liniei). Documentul are starea lui; Nucleul verifica starile permise de tranzactie.
    -- @Ids = documentele cerute (core.BigIdList), doar ale firmei. Cifrele (SP-29): PurchaseRequestLine.LineStatus 1 linie activa (2 respinsa).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Kind = 1
        SELECT r.Id AS DocumentId, l.Id AS LineId, r.[Status] AS DocumentStatus, CONVERT(decimal(19,6), ISNULL(l.ApprovedQty, l.Qty) * l.UomFactor) AS Qty,
               ISNULL(v.Name, l.Description) AS Label, m.Code AS Unit
        FROM purch.PurchaseRequest AS r JOIN @Ids AS d ON d.Id = r.Id
        JOIN purch.PurchaseRequestLine AS l ON l.RequestId = r.Id AND l.LineStatus = 1
        JOIN core.UnitOfMeasure AS m ON m.Id = l.UomId
        LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        WHERE r.CompanyId = @CompanyId;
    ELSE
        SELECT n.Id AS DocumentId, l.Id AS LineId, n.[Status] AS DocumentStatus, l.QtyBase AS Qty, ISNULL(v.Name, l.Description) AS Label, N'' AS Unit
        FROM purch.PurchaseNeed AS n JOIN @Ids AS d ON d.Id = n.Id
        JOIN purch.PurchaseNeedLine AS l ON l.NeedId = n.Id
        LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        WHERE n.CompanyId = @CompanyId;
END;
