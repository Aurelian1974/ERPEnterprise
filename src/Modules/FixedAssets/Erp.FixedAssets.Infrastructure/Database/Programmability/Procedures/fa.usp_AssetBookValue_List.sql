CREATE OR ALTER PROCEDURE fa.usp_AssetBookValue_List
    @AssetId  bigint,
    @AsOf     date = NULL
AS
BEGIN
    -- Valorile pe regim ale unei fise (02.15 M2 3.2, 6), din jurnal: fara data, valorile curente din vederea indexata fa.vw_AssetBookBalance;
    -- cu data, suma randurilor jurnalului cu efect pana in luna datei (PeriodDate <= data). Lunile ramase = durata − lunile amortizate anterior
    -- intrarii in evidenta − lunile amortizate in jurnal (cel putin 0).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Totals AS (
        SELECT v.AssetId, v.BookCode, v.IntakeValue, v.ImprovementValue, v.GrossValue, v.AccumulatedDepreciation, v.Impairment, v.RevaluationReserve,
               v.UnitsUsed, v.DepreciatedMonths
        FROM fa.vw_AssetBookBalance AS v WITH (NOEXPAND)
        WHERE @AsOf IS NULL AND v.AssetId = @AssetId
        UNION ALL
        SELECT l.AssetId, l.BookCode,
               SUM(CASE WHEN l.MovementType IN ('INTAKE', 'ADJUST') THEN l.GrossDelta ELSE 0 END),
               SUM(CASE WHEN l.MovementType = 'IMPROVEMENT' THEN l.GrossDelta ELSE 0 END),
               SUM(l.GrossDelta), SUM(l.DepreciationDelta), SUM(l.ImpairmentDelta), SUM(l.ReserveDelta), SUM(l.UnitsDelta), SUM(CAST(l.MonthsDelta AS int))
        FROM fa.AssetLedger AS l
        WHERE @AsOf IS NOT NULL AND l.AssetId = @AssetId AND l.PeriodDate <= @AsOf
        GROUP BY l.AssetId, l.BookCode)
    SELECT b.BookCode,
           ISNULL(t.IntakeValue, 0) AS IntakeValue,
           ISNULL(t.ImprovementValue, 0) AS ImprovementValue,
           ISNULL(t.GrossValue, 0) AS GrossValue,
           ISNULL(t.AccumulatedDepreciation, 0) AS AccumulatedDepreciation,
           ISNULL(t.Impairment, 0) AS Impairment,
           ISNULL(t.RevaluationReserve, 0) AS RevaluationReserve,
           ISNULL(t.GrossValue, 0) - ISNULL(t.AccumulatedDepreciation, 0) - ISNULL(t.Impairment, 0) AS NetValue,
           CAST(CASE WHEN b.UsefulLifeMonths - b.PriorDepreciationMonths - ISNULL(t.DepreciatedMonths, 0) > 0
                     THEN b.UsefulLifeMonths - b.PriorDepreciationMonths - ISNULL(t.DepreciatedMonths, 0) ELSE 0 END AS smallint) AS RemainingMonths,
           b.IsSuspended
    FROM fa.AssetBook AS b
    JOIN fa.AssetBookType AS bt ON bt.Code = b.BookCode
    LEFT JOIN Totals AS t ON t.AssetId = b.AssetId AND t.BookCode = b.BookCode
    WHERE b.AssetId = @AssetId
    ORDER BY bt.SortOrder, b.BookCode;
END;
