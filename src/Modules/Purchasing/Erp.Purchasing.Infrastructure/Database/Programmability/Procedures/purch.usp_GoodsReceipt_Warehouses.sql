CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Warehouses
    @CompanyId int
AS
BEGIN
    -- Gestiunile in care firma are NIR-uri, in orice stare si inclusiv cele dezactivate intre timp: aplicatia pastreaza numai pe cele permise utilizatorului (A4 8)
    -- inainte de a cere „Receptii de azi” (purch.usp_GoodsReceipt_Today).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT DISTINCT r.WarehouseId FROM purch.GoodsReceipt AS r WHERE r.CompanyId = @CompanyId;
END;
