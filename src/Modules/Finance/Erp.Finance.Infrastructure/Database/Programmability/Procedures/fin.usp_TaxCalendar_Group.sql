CREATE OR ALTER PROCEDURE fin.usp_TaxCalendar_Group
    @UserId  int,
    @From    date,
    @To      date
AS
BEGIN
    -- SP-25, exceptie: ecran pe mai multe firme: firmele vin din drepturile actorului (@ActorId, core.fn_UserCompanies), nu dintr-o singura firma.
    -- Calendarul fiscal pe firmele grupului (macheta c4-01, C4.7b): termenele din interval ale firmelor active la care utilizatorul are dreptul
    -- Fin.Tax.View (core.fn_UserCompanies), cu declaratia perioadei (cea depusa in vigoare, altfel cea in lucru), starea si marcajul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT co.Id AS CompanyId, co.Code AS CompanyCode, co.Name AS CompanyName, c.FormCode, f.Name AS FormName, c.PeriodFrom, c.PeriodTo, c.DueDate,
        r.Id AS ReturnId, r.Status, ISNULL(r.NeedsReview, 0) AS NeedsReview, r.AmountDue
    FROM core.fn_UserCompanies(@UserId, N'Fin.Tax.View') AS u
    JOIN core.Company AS co ON co.Id = u.CompanyId AND co.IsActive = 1
    JOIN fin.TaxCalendarItem AS c ON c.CompanyId = co.Id
    JOIN fin.TaxForm AS f ON f.Code = c.FormCode
    OUTER APPLY (SELECT TOP (1) t.Id, t.Status, t.NeedsReview, t.AmountDue FROM fin.TaxReturn AS t
                 WHERE t.CompanyId = c.CompanyId AND t.FormCode = c.FormCode AND t.PeriodFrom = c.PeriodFrom AND t.Status <> 5
                 ORDER BY CASE WHEN t.Status = 4 THEN 0 ELSE 1 END, t.Id DESC) AS r
    WHERE c.DueDate BETWEEN @From AND @To
    ORDER BY c.DueDate, co.Name, c.FormCode;
END;
