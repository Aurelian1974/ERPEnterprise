CREATE OR ALTER PROCEDURE fin.usp_TaxCalendar_List
    @CompanyId  int,
    @From       date,
    @To         date
AS
BEGIN
    -- Calendarul fiscal (macheta c4-01): termenele din interval, cu declaratia perioadei (cea depusa in vigoare, altfel cea in lucru; C4.2b),
    -- starea ei si marcajul „De verificat”.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT c.FormCode, f.Name AS FormName, c.PeriodFrom, c.PeriodTo, c.DueDate, r.Id AS ReturnId, r.Status, r.NeedsReview, r.AmountDue
    FROM fin.TaxCalendarItem AS c
    JOIN fin.TaxForm AS f ON f.Code = c.FormCode
    OUTER APPLY (SELECT TOP (1) t.Id, t.Status, t.NeedsReview, t.AmountDue FROM fin.TaxReturn AS t
                 WHERE t.CompanyId = c.CompanyId AND t.FormCode = c.FormCode AND t.PeriodFrom = c.PeriodFrom AND t.Status <> 5
                 ORDER BY CASE WHEN t.Status = 4 THEN 0 ELSE 1 END, t.Id DESC) AS r
    WHERE c.CompanyId = @CompanyId AND c.DueDate BETWEEN @From AND @To
    ORDER BY c.DueDate, c.FormCode;
END;
