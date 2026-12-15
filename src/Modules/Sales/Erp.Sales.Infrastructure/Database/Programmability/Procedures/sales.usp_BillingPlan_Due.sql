CREATE OR ALTER PROCEDURE sales.usp_BillingPlan_Due
    @CompanyId int,
    @OnDate    date
AS
BEGIN
    -- Planurile active cu factura de emis pana la ziua data (02.03, V5 3.6, jobul BillingPlansDue).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT Id FROM sales.BillingPlan
    WHERE CompanyId = @CompanyId AND [Status] = 3 AND NextBillingDate IS NOT NULL AND NextBillingDate <= @OnDate
    ORDER BY NextBillingDate, Id;
END;
