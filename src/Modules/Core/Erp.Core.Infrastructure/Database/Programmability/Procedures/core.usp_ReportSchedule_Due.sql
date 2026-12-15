CREATE OR ALTER PROCEDURE core.usp_ReportSchedule_Due
    @Now datetime2(3)
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- Programarile active scadente (NextRunAt <= @Now), din toate firmele active (02.01, 3.5; A4.3), cu vizualizarea lor; cele mai vechi intai.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Id, s.CompanyId, s.OwnerUserId, s.Frequency, CONVERT(char(5), s.RunTime, 108) AS RunTime, s.[DayOfWeek], s.[DayOfMonth], s.Format, s.SendOnlyIfRows,
           v.[Name] AS ViewName, v.ReportCode, v.FiltersJson
    FROM core.ReportSchedule AS s
    JOIN core.ReportView AS v ON v.Id = s.ReportViewId
    JOIN core.Company AS c ON c.Id = s.CompanyId AND c.IsActive = 1
    WHERE s.IsActive = 1 AND s.NextRunAt <= @Now
    ORDER BY s.NextRunAt, s.Id;
END;
