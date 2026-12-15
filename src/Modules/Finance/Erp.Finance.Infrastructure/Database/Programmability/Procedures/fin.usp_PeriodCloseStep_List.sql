CREATE OR ALTER PROCEDURE fin.usp_PeriodCloseStep_List
AS
BEGIN
    -- Definitiile pasilor listei de verificari (C3 3.3, macheta c3-02): livrati si proprii, activi sau nu, in ordinea listei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT Code, Name, Description, SortOrder, IsSystem, IsActive, RowVersion FROM fin.PeriodCloseStepDefinition ORDER BY SortOrder, Code;
END;
