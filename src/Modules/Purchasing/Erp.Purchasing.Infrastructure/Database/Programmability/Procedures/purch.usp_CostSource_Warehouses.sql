CREATE OR ALTER PROCEDURE purch.usp_CostSource_Warehouses
    @CompanyId int
AS
BEGIN
    -- Gestiunile in care firma are NIR-uri validate, inclusiv cele dezactivate intre timp: aplicatia pastreaza numai pe cele permise utilizatorului (A4 8).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT DISTINCT r.WarehouseId FROM purch.GoodsReceipt AS r WHERE r.CompanyId = @CompanyId AND r.[Status] = 3;
END;
