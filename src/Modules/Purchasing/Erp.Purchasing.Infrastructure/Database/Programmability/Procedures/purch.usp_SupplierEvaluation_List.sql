CREATE OR ALTER PROCEDURE purch.usp_SupplierEvaluation_List
    @CompanyId int,
    @Status    tinyint = NULL,
    @AfterId   bigint = NULL,
    @Take      int = 500
AS
BEGIN
    -- Evaluarile furnizorilor (02.04 A7 10: evaluari scadente, pe decizie, actiuni deschise), cele mai noi intai.
    -- Pe pagini (SP-10): @Take evaluari de dupa ultima citita (@AfterId; NULL = prima pagina, cat arata ecranul). RECOMPILE: filtre optionale (SP-11).
    -- Starea evaluarii (SupplierEvaluation.Status): 1 ciorna, 2 trimisa, 3 validata, 9 anulata; decizia (Decision): 1 aprobat, 2 aprobat conditionat,
    -- 3 neaprobat; actiunea (SupplierEvaluationAction.Status): 3 inchisa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Take) e.Id, e.Number, e.PartnerId, p.Name AS PartnerName, e.PeriodFrom, e.PeriodTo, e.CalculatedScore, e.FinalScore, e.FinalClass, e.Decision,
           e.NextEvaluationDate, e.[Status],
           (SELECT COUNT(*) FROM purch.SupplierEvaluationAction AS a WHERE a.EvaluationId = e.Id AND a.[Status] <> 3) AS OpenActions
    FROM purch.SupplierEvaluation AS e JOIN core.Partner AS p ON p.Id = e.PartnerId
    WHERE e.CompanyId = @CompanyId AND (@Status IS NULL OR e.[Status] = @Status) AND (@AfterId IS NULL OR e.Id < @AfterId)
    ORDER BY e.Id DESC
    OPTION (RECOMPILE);
END;
GO
