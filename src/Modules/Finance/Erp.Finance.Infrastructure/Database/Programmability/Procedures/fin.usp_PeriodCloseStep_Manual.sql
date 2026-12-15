CREATE OR ALTER PROCEDURE fin.usp_PeriodCloseStep_Manual
    @CompanyId  int,
    @PeriodId   int
AS
BEGIN
    -- Pasii proprii activi ai clientului (C3 3.3; Fin 1.25) si confirmarea lor pe luna: cine, cand, cu ce nota; neconfirmat = pas neindeplinit.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT d.Code, d.Name, d.Description, c.Note, c.ConfirmedAt, u.DisplayName AS ConfirmedByName
    FROM fin.PeriodCloseStepDefinition AS d
    LEFT JOIN fin.PeriodCloseStepConfirmation AS c ON c.CompanyId = @CompanyId AND c.PeriodId = @PeriodId AND c.StepCode = d.Code
    LEFT JOIN core.[User] AS u ON u.Id = c.ConfirmedBy
    WHERE d.IsSystem = 0 AND d.IsActive = 1
    ORDER BY d.SortOrder, d.Code;
END;
