CREATE OR ALTER PROCEDURE inv.usp_StockMonthlyBalance_Invalidate
    @CompanyId int,
    @FromDate  date
AS
BEGIN
    -- Redeschiderea unei luni (02.05, S7 3.2): soldurile lunare construite de la luna ei incolo devin de refacut.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE inv.StockMonthlyPeriod SET IsStale = 1 WHERE CompanyId = @CompanyId AND IsStale = 0 AND PeriodEnd >= @FromDate;
    SELECT @@ROWCOUNT AS Invalidated;
END;
