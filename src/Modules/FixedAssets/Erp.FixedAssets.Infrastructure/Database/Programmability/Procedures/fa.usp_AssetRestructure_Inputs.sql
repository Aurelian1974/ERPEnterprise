CREATE OR ALTER PROCEDURE fa.usp_AssetRestructure_Inputs
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Datele calculului sumelor mutate (02.15 M4 3.4; C#, RestructureCalculator): soldurile fiecarei surse pe regim, apoi tintele cu procentul sau
    -- valoarea bruta, in ordinea liniilor (diferenta de rotunjire merge pe ultima).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.AssetId, b.BookCode, ISNULL(v.GrossValue, 0) AS GrossValue, ISNULL(v.AccumulatedDepreciation, 0) AS AccumulatedDepreciation,
           ISNULL(v.Impairment, 0) AS Impairment, ISNULL(v.RevaluationReserve, 0) AS RevaluationReserve
    FROM fa.AssetRestructureSource AS s
    JOIN fa.AssetRestructure AS r ON r.Id = s.AssetRestructureId AND r.CompanyId = @CompanyId
    JOIN fa.AssetBook AS b ON b.AssetId = s.AssetId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
    WHERE s.AssetRestructureId = @Id
    ORDER BY s.LineNumber, b.BookCode;

    SELECT t.LineNumber, t.KeepsSource, t.SharePercent, t.GrossAmount
    FROM fa.AssetRestructureTarget AS t
    JOIN fa.AssetRestructure AS r ON r.Id = t.AssetRestructureId AND r.CompanyId = @CompanyId
    WHERE t.AssetRestructureId = @Id
    ORDER BY t.LineNumber;
END;
