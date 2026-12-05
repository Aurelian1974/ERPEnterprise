CREATE OR ALTER PROCEDURE sales.usp_Fact_Finalize
    @CompanyId int,
    @Year      smallint,
    @Month     tinyint
AS
BEGIN
    -- Marja definitiva (02.03, V7 regula 3): randurile lunii inchise in Stocuri (si ale lunilor dinainte) nu isi mai schimba costul. Intoarce cate randuri.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE sales.SalesFactLine SET IsFinal = 1, FinalizedAt = SYSUTCDATETIME()
    WHERE CompanyId = @CompanyId AND IsFinal = 0 AND PeriodMonth <= DATEFROMPARTS(@Year, @Month, 1);
    SELECT @@ROWCOUNT AS Finalized;
END;
GO
