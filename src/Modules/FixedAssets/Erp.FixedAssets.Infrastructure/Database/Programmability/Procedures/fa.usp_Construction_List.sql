CREATE OR ALTER PROCEDURE fa.usp_Construction_List
    @CompanyId  int,
    @Status     tinyint = NULL
AS
BEGIN
    -- Investitiile in curs ale firmei (02.15 M2 3.5, raportul „Investitii in curs”, M2 10): bugetul, acumulatul, decontatul si ramasul, cele mai noi intai.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Number, c.Name, c.StartDate, g.Code AS AssetGroupCode, d.Code AS ProjectCode, c.Budget, c.AccumulatedAmount, c.SettledAmount,
           c.AccumulatedAmount - c.SettledAmount AS RemainingAmount, c.Status
    FROM fa.ConstructionInProgress AS c
    JOIN fa.AssetGroup AS g ON g.Id = c.AssetGroupId
    JOIN core.DimensionValue AS d ON d.Id = c.ProjectId
    WHERE c.CompanyId = @CompanyId AND (@Status IS NULL OR c.Status = @Status)
    ORDER BY c.StartDate DESC, c.Id DESC;
END;
