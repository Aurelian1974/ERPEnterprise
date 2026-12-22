CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_List
    @CompanyId int,
    @Status    tinyint = NULL
AS
BEGIN
    -- Lista necesarelor (02.04 A2 11), cu numarul de linii si valoarea estimata in moneda liniilor (SP-11).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    SELECT TOP (200) n.Id, n.Number, n.DocDate, n.HorizonDate, n.CalculatedBy, n.[Status],
           (SELECT COUNT(*) FROM purch.PurchaseNeedLine AS l WHERE l.NeedId = n.Id) AS LineCount,
           ISNULL((SELECT SUM(v.Value) FROM purch.PurchaseNeedLine AS l
                   CROSS APPLY (SELECT CAST(rnd.Amount AS decimal(19,2)) AS Value FROM core.fn_RoundAmount(l.QtyBase / l.UomFactor * ISNULL(l.UnitPrice, 0), @AmountDecimals, @RoundingMode) AS rnd) AS v
                   WHERE l.NeedId = n.Id), 0) AS EstimatedValue
    FROM purch.PurchaseNeed AS n
    WHERE n.CompanyId = @CompanyId AND (@Status IS NULL OR n.[Status] = @Status)
    ORDER BY n.Id DESC;
END;
