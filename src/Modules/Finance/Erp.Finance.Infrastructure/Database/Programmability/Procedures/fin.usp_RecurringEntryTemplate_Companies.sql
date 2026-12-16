CREATE OR ALTER PROCEDURE fin.usp_RecurringEntryTemplate_Companies
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- Firmele cu sabloane recurente active (jobul de generare, C2 3.8).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT DISTINCT CompanyId FROM fin.RecurringEntryTemplate WHERE IsActive = 1 ORDER BY CompanyId;
END;
