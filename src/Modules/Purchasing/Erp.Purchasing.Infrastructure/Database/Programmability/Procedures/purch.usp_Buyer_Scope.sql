CREATE OR ALTER PROCEDURE purch.usp_Buyer_Scope
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Vizibilitatea pe achizitor (02.04 A7 3.1): BuyerDataScope al firmei si daca utilizatorul e achizitor (are furnizori atribuiti in BuyerAssignment).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ISNULL((SELECT BuyerDataScope FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId), 0) AS Scope,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM purch.BuyerAssignment WHERE CompanyId = @CompanyId AND UserId = @UserId AND PartnerId IS NOT NULL) THEN 1 ELSE 0 END AS bit) AS IsBuyer,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM purch.BuyerAssignment WHERE CompanyId = @CompanyId AND UserId = @UserId) THEN 1 ELSE 0 END AS bit) AS HasAssignments;
END;
GO
