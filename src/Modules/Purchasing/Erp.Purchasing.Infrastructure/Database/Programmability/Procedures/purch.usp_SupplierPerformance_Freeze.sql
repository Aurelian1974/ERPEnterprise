CREATE OR ALTER PROCEDURE purch.usp_SupplierPerformance_Freeze
    @CompanyId int,
    @Month     date
AS
BEGIN
    -- Inchiderea lunii (PerioadaContabilaInchisa, 02.04 A7 4.1 pasul 2): instantaneele lunii nu se mai recalculeaza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE purch.SupplierPerformanceMonth SET IsFrozen = 1
    WHERE CompanyId = @CompanyId AND [Month] = DATEFROMPARTS(YEAR(@Month), MONTH(@Month), 1) AND IsFrozen = 0;
END;
GO
