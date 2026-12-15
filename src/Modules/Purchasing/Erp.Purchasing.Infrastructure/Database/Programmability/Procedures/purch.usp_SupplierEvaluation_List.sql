CREATE OR ALTER PROCEDURE purch.usp_SupplierEvaluation_List
    @CompanyId int,
    @Status    tinyint = NULL
AS
BEGIN
    -- Evaluarile furnizorilor (02.04 A7 10: evaluari scadente, pe decizie, actiuni deschise).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) e.Id, e.Number, e.PartnerId, p.Name AS PartnerName, e.PeriodFrom, e.PeriodTo, e.CalculatedScore, e.FinalScore, e.FinalClass, e.Decision,
           e.NextEvaluationDate, e.[Status],
           (SELECT COUNT(*) FROM purch.SupplierEvaluationAction AS a WHERE a.EvaluationId = e.Id AND a.[Status] <> 3) AS OpenActions
    FROM purch.SupplierEvaluation AS e JOIN core.Partner AS p ON p.Id = e.PartnerId
    WHERE e.CompanyId = @CompanyId AND (@Status IS NULL OR e.[Status] = @Status)
    ORDER BY e.Id DESC;
END;
GO
