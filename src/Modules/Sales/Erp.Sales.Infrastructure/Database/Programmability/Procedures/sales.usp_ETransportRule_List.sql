CREATE OR ALTER PROCEDURE sales.usp_ETransportRule_List
    @CompanyId  int,
    @OnDate     date = NULL,
    @ActiveOnly bit = 0
AS
BEGIN
    -- Regulile e-Transport ale firmei (02.03, V4 3.7): cele livrate (CompanyId gol) si cele proprii; cu @OnDate, doar cele valabile la data data.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT Id, CompanyId, Code, Name, Scope, CnCodePrefixes, MinGrossWeightKg, MinValueRon, ThresholdBasis, ValidFrom, ValidTo, IsActive, IsSystem, RowVersion
    FROM sales.ETransportRule
    WHERE (CompanyId IS NULL OR CompanyId = @CompanyId) AND (@ActiveOnly = 0 OR IsActive = 1)
      AND (@OnDate IS NULL OR (ValidFrom <= @OnDate AND (ValidTo IS NULL OR ValidTo >= @OnDate)))
    ORDER BY Scope, Code;
END;
