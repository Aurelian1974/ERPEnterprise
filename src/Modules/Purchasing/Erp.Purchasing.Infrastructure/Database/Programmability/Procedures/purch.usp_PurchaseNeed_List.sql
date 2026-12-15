CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_List
    @CompanyId int,
    @Status    tinyint = NULL
AS
BEGIN
    -- Lista necesarelor (02.04 A2 11), cu numarul de linii si valoarea estimata in moneda liniilor (SP-11).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (200) n.Id, n.Number, n.DocDate, n.HorizonDate, n.CalculatedBy, n.[Status],
           (SELECT COUNT(*) FROM purch.PurchaseNeedLine AS l WHERE l.NeedId = n.Id) AS LineCount,
           ISNULL((SELECT SUM(ROUND(l.QtyBase / l.UomFactor * ISNULL(l.UnitPrice, 0), 2)) FROM purch.PurchaseNeedLine AS l WHERE l.NeedId = n.Id), 0) AS EstimatedValue
    FROM purch.PurchaseNeed AS n
    WHERE n.CompanyId = @CompanyId AND (@Status IS NULL OR n.[Status] = @Status)
    ORDER BY n.Id DESC;
END;
