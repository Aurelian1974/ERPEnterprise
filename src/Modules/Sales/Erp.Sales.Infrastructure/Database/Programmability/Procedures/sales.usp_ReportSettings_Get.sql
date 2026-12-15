CREATE OR ALTER PROCEDURE sales.usp_ReportSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile rapoartelor si comisioanelor (02.03, V7 3.8, macheta v7-08); randul exista dupa sales.usp_SalesSettings_Ensure.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT s.ServiceCompleteTolerancePct, s.ServiceOnTimeLateDays, s.CommissionCalcDay, s.InactiveCustomerDays, s.DecliningCustomerPct, s.ClassAPct, s.ClassBPct,
           s.RowVersion
    FROM sales.SalesSettings AS s WHERE s.CompanyId = @CompanyId;
END;
GO
