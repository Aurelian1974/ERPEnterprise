CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_UserDraft
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Ciorna de necesar a utilizatorului, inlocuita de un calcul nou (02.04 A2 4.2 pasul 8).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (1) Id FROM purch.PurchaseNeed WHERE CompanyId = @CompanyId AND CalculatedBy = @UserId AND [Status] = 1 ORDER BY Id DESC;
END;
