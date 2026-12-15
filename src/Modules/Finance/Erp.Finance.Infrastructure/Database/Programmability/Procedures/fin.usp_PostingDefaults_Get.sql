CREATE OR ALTER PROCEDURE fin.usp_PostingDefaults_Get
    @CompanyId int
AS
BEGIN
    -- Valorile implicite ale contarii pe firma (C1 3.2; Contabilitate › Conturi implicite): centrul de cost implicit (setarea
    -- Fin.Posting.DefaultCostCenterId, gol = fara) si centrele de cost active ale firmei din care se alege.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TRY_CAST(NULLIF(s.Value, N'') AS int) AS DefaultCostCenterId
    FROM (SELECT 1 AS One) AS x
    LEFT JOIN fin.CompanySetting AS s ON s.CompanyId = @CompanyId AND s.Code = 'Fin.Posting.DefaultCostCenterId';

    SELECT d.Id, d.Code, d.Name
    FROM core.DimensionValue AS d
    WHERE d.CompanyId = @CompanyId AND d.DimensionType = 'COST_CENTER' AND d.IsActive = 1
    ORDER BY d.Code;
END;
