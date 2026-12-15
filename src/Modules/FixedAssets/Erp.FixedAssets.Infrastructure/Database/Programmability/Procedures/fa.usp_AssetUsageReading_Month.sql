CREATE OR ALTER PROCEDURE fa.usp_AssetUsageReading_Month
    @CompanyId    int,
    @PeriodMonth  date
AS
BEGIN
    -- Ecranul m3-04 (02.15 M3 3.3; pasul M3.3): fisele cu un regim pe unitati produse care se amortizeaza in luna (in functiune sau in conservare,
    -- cu luna de inceput cel tarziu luna ceruta), cu unitatea, totalul estimat, cumulatul pana la luna, citirea lunii anterioare si a lunii, sursa,
    -- cota planului pe BOOK in luna si daca luna e deja amortizata (citirea nu se mai schimba).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id AS AssetId, a.InventoryNumber, a.Name, p.UnitsBasis, b.UnitsTotal,
           ISNULL((SELECT SUM(x.Units) FROM fa.AssetUsageReading AS x WHERE x.AssetId = a.Id AND x.PeriodMonth >= b.DepreciationStart
                   AND x.PeriodMonth < @PeriodMonth), 0) AS UnitsBefore,
           prev.Units AS PreviousUnits, cur.Units, cur.MeterValue, cur.Source, COALESCE(um.DisplayName, uc.DisplayName) AS EnteredBy,
           (SELECT s.Amount FROM fa.DepreciationSchedule AS s WHERE s.AssetBookId = b.Id AND s.PeriodMonth = @PeriodMonth AND s.IsCurrent = 1) AS BookAmount,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM fa.DepreciationRun AS d WHERE d.CompanyId = @CompanyId AND d.Status = 3 AND d.PeriodMonth >= @PeriodMonth)
                       OR EXISTS (
               SELECT 1 FROM fa.AssetLedger AS g
               WHERE g.AssetId = a.Id AND g.MovementType = 'DEPRECIATION' AND g.PeriodDate >= @PeriodMonth
               GROUP BY g.PeriodDate, g.BookCode
               HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0) THEN 1 ELSE 0 END AS bit) AS IsLocked
    FROM fa.Asset AS a
    CROSS APPLY (
        -- Regimul pe unitati folosit la afisare: BOOK daca il are, altfel primul (IFRS).
        SELECT TOP (1) bb.Id, bb.UnitsTotal, bb.DepreciationStart, bb.DepreciationProfileId
        FROM fa.AssetBook AS bb
        JOIN fa.DepreciationProfile AS pp ON pp.Id = bb.DepreciationProfileId AND pp.Method = 4
        WHERE bb.AssetId = a.Id
        ORDER BY CASE bb.BookCode WHEN 'BOOK' THEN 0 ELSE 1 END, bb.BookCode
    ) AS b
    JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
    LEFT JOIN fa.AssetUsageReading AS cur ON cur.AssetId = a.Id AND cur.PeriodMonth = @PeriodMonth
    LEFT JOIN fa.AssetUsageReading AS prev ON prev.AssetId = a.Id AND prev.PeriodMonth = DATEADD(MONTH, -1, @PeriodMonth)
    LEFT JOIN core.[User] AS uc ON uc.Id = cur.CreatedBy
    LEFT JOIN core.[User] AS um ON um.Id = cur.ModifiedBy
    WHERE a.CompanyId = @CompanyId AND a.Status IN (2, 3) AND b.DepreciationStart <= @PeriodMonth
    ORDER BY a.InventoryNumber;
END;
