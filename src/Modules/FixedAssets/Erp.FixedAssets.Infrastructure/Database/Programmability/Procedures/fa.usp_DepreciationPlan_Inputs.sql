CREATE OR ALTER PROCEDURE fa.usp_DepreciationPlan_Inputs
    @CompanyId    int,
    @AssetIds     fa.AssetIdList READONLY,
    @OnlyMissing  bit = 0,
    @EffectiveMonth date = NULL
AS
BEGIN
    -- Datele regimurilor pentru calculul planului in C# (02.15 M3 3.1; pasul M3.2): profilul, durata, luna de inceput, valorile curente din jurnal,
    -- lunile deja amortizate, ultima luna amortizata si luna preluarii initiale; apoi citirile fiselor pe unitati produse. Cu @OnlyMissing = 1: toate regimurile firmei in functiune sau in conservare, cu luna de
    -- inceput si fara plan curent (completarea planurilor fiselor puse in functiune inainte de M3); altfel regimurile fiselor date.
    -- Cu @EffectiveMonth (operatiile M4, decizia 3 a detalierii M4): PlannedBeforeEffect = suma planului curent intre prima luna neamortizata si luna
    -- efectului, care ramane neschimbata, si lunile lui (cele fara rand, suspendate in conservare, nu consuma durata); versiunea noua incepe din luna efectului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Books TABLE (AssetBookId bigint NOT NULL PRIMARY KEY);
    IF @OnlyMissing = 1
        INSERT INTO @Books (AssetBookId)
        SELECT b.Id
        FROM fa.AssetBook AS b
        JOIN fa.Asset AS a ON a.Id = b.AssetId
        JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
        WHERE a.CompanyId = @CompanyId AND a.Status IN (2, 3) AND b.DepreciationStart IS NOT NULL AND (p.Method IN (1, 2, 3)
              OR (p.Method = 4 AND EXISTS (SELECT 1 FROM fa.AssetUsageReading AS r WHERE r.AssetId = b.AssetId AND r.PeriodMonth >= b.DepreciationStart)))
          AND NOT EXISTS (SELECT 1 FROM fa.DepreciationSchedule AS s WHERE s.AssetBookId = b.Id AND s.IsCurrent = 1);
    ELSE
        INSERT INTO @Books (AssetBookId)
        SELECT b.Id
        FROM fa.AssetBook AS b
        JOIN fa.Asset AS a ON a.Id = b.AssetId
        JOIN @AssetIds AS i ON i.Id = a.Id
        WHERE a.CompanyId = @CompanyId;

    SELECT b.Id AS AssetBookId, b.AssetId, b.BookCode, a.Status AS AssetStatus, p.Method, p.DegressiveCoefficients, p.AcceleratedFirstYearPct,
           p.SwitchToLinear, p.RoundingMode, COALESCE(CASE WHEN b.BookCode = 'IFRS' THEN gb.StartConvention END, p.StartConvention) AS StartConvention,
           b.UsefulLifeMonths, b.PriorDepreciationMonths, b.DepreciationStart, b.SalvageValue, b.IsSuspended, b.UnitsTotal,
           ISNULL(v.GrossValue, 0) AS GrossValue, ISNULL(v.AccumulatedDepreciation, 0) AS AccumulatedDepreciation, ISNULL(v.Impairment, 0) AS Impairment,
           ISNULL(v.DepreciatedMonths, 0) AS DepreciatedMonths, ISNULL(v.UnitsUsed, 0) AS UnitsUsed, d.LastMonth AS LastDepreciatedMonth, o.OpeningMonth,
           ISNULL(e.Planned, 0) AS PlannedBeforeEffect, ISNULL(e.PlannedMonths, 0) AS PlannedMonthsBeforeEffect
    FROM @Books AS k
    JOIN fa.AssetBook AS b ON b.Id = k.AssetBookId
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
    LEFT JOIN fa.AssetGroupBook AS gb ON gb.AssetGroupId = a.AssetGroupId AND gb.BookCode = b.BookCode
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
    OUTER APPLY (
        -- Ultima luna cu amortizare ramasa dupa storno (randurile stornate se anuleaza prin semnul opus).
        SELECT MAX(x.PeriodDate) AS LastMonth
        FROM (SELECT g.PeriodDate
              FROM fa.AssetLedger AS g
              WHERE g.AssetId = b.AssetId AND g.BookCode = b.BookCode AND g.MovementType = 'DEPRECIATION'
              GROUP BY g.PeriodDate
              HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0) AS x
    ) AS d
    OUTER APPLY (
        -- Luna preluarii initiale cu amortizare anterioara (MFI-INI, M2 3.8): planul continua din luna urmatoare ei.
        SELECT MIN(g.PeriodDate) AS OpeningMonth
        FROM fa.AssetLedger AS g
        WHERE g.AssetId = b.AssetId AND g.BookCode = b.BookCode AND g.MovementType = 'INTAKE' AND g.DepreciationDelta > 0
    ) AS o
    OUTER APPLY (
        SELECT SUM(s.Amount) AS Planned, COUNT(*) AS PlannedMonths
        FROM fa.DepreciationSchedule AS s
        WHERE @EffectiveMonth IS NOT NULL AND s.AssetBookId = b.Id AND s.IsCurrent = 1 AND s.PeriodMonth < @EffectiveMonth
          AND s.PeriodMonth > ISNULL(d.LastMonth, '19000101')
    ) AS e
    ORDER BY b.AssetId, b.BookCode;

    -- Citirile fiselor cu regim pe unitati produse (M3.3), din care se scrie planul lor.
    SELECT r.AssetId, r.PeriodMonth, r.Units
    FROM fa.AssetUsageReading AS r
    WHERE EXISTS (SELECT 1 FROM @Books AS k JOIN fa.AssetBook AS b ON b.Id = k.AssetBookId
                  JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId AND p.Method = 4 WHERE b.AssetId = r.AssetId)
    ORDER BY r.AssetId, r.PeriodMonth;
END;
