CREATE OR ALTER PROCEDURE inv.usp_StockMonthlyBalance_Refresh
    @CompanyId int,
    @PeriodEnd date = NULL,
    @UserId    int
AS
BEGIN
    -- Construirea soldurilor lunare (02.05, S7 3.2): luna ceruta (inchiderea operativa) si lunile marcate de refacut, in ordine cronologica, ca
    -- fiecare sa porneasca din luna valabila dinainte. Intoarce lunile construite.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Months TABLE (PeriodEnd date PRIMARY KEY);
    INSERT INTO @Months SELECT PeriodEnd FROM inv.StockMonthlyPeriod WHERE CompanyId = @CompanyId AND IsStale = 1;
    IF @PeriodEnd IS NOT NULL AND NOT EXISTS (SELECT 1 FROM @Months WHERE PeriodEnd = EOMONTH(@PeriodEnd))
        INSERT INTO @Months VALUES (EOMONTH(@PeriodEnd));

    DECLARE @Built TABLE (PeriodEnd date, Rows int);
    DECLARE @Month date = (SELECT MIN(PeriodEnd) FROM @Months);
    WHILE @Month IS NOT NULL
    BEGIN
        INSERT INTO @Built EXEC inv.usp_StockMonthlyBalance_Build @CompanyId = @CompanyId, @PeriodEnd = @Month, @UserId = @UserId;
        SET @Month = (SELECT MIN(PeriodEnd) FROM @Months WHERE PeriodEnd > @Month);
    END;

    SELECT PeriodEnd, Rows FROM @Built ORDER BY PeriodEnd;
END;
