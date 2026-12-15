CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_Lock
    @CompanyId int
AS
BEGIN
    -- Serializeaza calculele de necesar ale firmei (02.04 A2 4.2, A2-A9): blocarea se ia la inceputul comenzii, in tranzactia ei, inainte de citirea referatelor,
    -- a stocului si a comenzilor pe drum, si se elibereaza la commit; altfel un calcul simultan ar citi aceleasi intrari. 53109 la depasirea asteptarii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @@TRANCOUNT = 0
        THROW 50000, N'usp_PurchaseNeed_Lock cere o tranzacție deschisă.', 1;

    DECLARE @Resource nvarchar(255) = CONCAT(N'PN:', @CompanyId), @Lock int;
    EXEC @Lock = sp_getapplock @Resource = @Resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
    IF @Lock < 0
        THROW 53109, N'Un alt calcul de necesar al firmei e în curs; reîncercați.', 1;
END
GO
