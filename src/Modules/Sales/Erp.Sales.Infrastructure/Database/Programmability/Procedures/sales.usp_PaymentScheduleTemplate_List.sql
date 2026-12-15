CREATE OR ALTER PROCEDURE sales.usp_PaymentScheduleTemplate_List
    @CompanyId int
AS
BEGIN
    -- Sabloanele de scadente in transe vazute de firma (02.03 V5 3.8): cele livrate (CompanyId gol, doar citire) si ale ei; (1) antetele, (2) transele.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT t.Id, t.Code, t.Name, t.IsActive, CAST(CASE WHEN t.CompanyId IS NULL THEN 1 ELSE 0 END AS bit) AS IsSystem, t.RowVersion,
           (SELECT COUNT(*) FROM sales.CustomerTerms AS c WHERE c.CompanyId = @CompanyId AND c.PaymentScheduleTemplateId = t.Id) AS CustomerCount
    FROM sales.PaymentScheduleTemplate AS t
    WHERE t.CompanyId IS NULL OR t.CompanyId = @CompanyId
    ORDER BY CASE WHEN t.CompanyId IS NULL THEN 0 ELSE 1 END, t.Code;

    SELECT l.TemplateId, l.Seq, l.Pct, l.DaysAfter
    FROM sales.PaymentScheduleTemplateLine AS l
    JOIN sales.PaymentScheduleTemplate AS t ON t.Id = l.TemplateId
    WHERE t.CompanyId IS NULL OR t.CompanyId = @CompanyId
    ORDER BY l.TemplateId, l.Seq;
END;
