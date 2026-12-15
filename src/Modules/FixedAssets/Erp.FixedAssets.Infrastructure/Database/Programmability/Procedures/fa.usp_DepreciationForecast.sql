CREATE OR ALTER PROCEDURE fa.usp_DepreciationForecast
    @CompanyId  int,
    @BookCode   varchar(4),
    @FromMonth  date,
    @ToMonth    date
AS
BEGIN
    -- Proiectia amortizarii (02.15 M3 3.7, IDepreciationForecast; pasul M3.8), doar citire.
    -- 1. Planurile curente ale regimului, pe luna, grupa si centrul de cost curent al fisei (fisele in functiune, in conservare sau amortizate complet).
    -- 2. Investitiile in curs deschise cu data PIF estimata: valoarea nedecontata, grupa tinta (sau grupa investitiei) cu profilul si durata regimului,
    --    clasa pentru durata propusa; planul lor il calculeaza aplicatia cu calculatorul fiselor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.PeriodMonth, a.AssetGroupId, g.Code AS AssetGroupCode, g.Name AS AssetGroupName, p.CostCenterId, cc.Code AS CostCenterCode,
           SUM(s.Amount) AS Amount
    FROM fa.DepreciationSchedule AS s
    JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    OUTER APPLY (SELECT TOP (1) x.CostCenterId FROM fa.AssetPlacement AS x WHERE x.AssetId = a.Id ORDER BY x.ValidFrom DESC) AS p
    LEFT JOIN core.DimensionValue AS cc ON cc.Id = p.CostCenterId
    WHERE a.CompanyId = @CompanyId AND a.Status IN (2, 3, 4) AND b.BookCode = @BookCode AND s.IsCurrent = 1
      AND s.PeriodMonth BETWEEN @FromMonth AND @ToMonth AND s.Amount > 0
    GROUP BY s.PeriodMonth, a.AssetGroupId, g.Code, g.Name, p.CostCenterId, cc.Code
    ORDER BY s.PeriodMonth, g.Code, cc.Code;

    SELECT c.Id AS ConstructionId, c.Number, c.Name, c.EstimatedCommissioningDate, c.AccumulatedAmount - c.SettledAmount
               + CASE WHEN @BookCode = 'IFRS' THEN c.IfrsOnlyAmount - c.IfrsOnlySettled ELSE 0 END AS OpenAmount,
           g.Id AS AssetGroupId, g.Code AS AssetGroupCode, g.Name AS AssetGroupName, gb.DefaultLifeMonths, cl.MinLifeYears, cl.MaxLifeYears,
           pr.Method, pr.DegressiveCoefficients, pr.AcceleratedFirstYearPct, pr.SwitchToLinear, pr.RoundingMode,
           COALESCE(CASE WHEN @BookCode = 'IFRS' THEN gb.StartConvention END, pr.StartConvention) AS StartConvention
    FROM fa.ConstructionInProgress AS c
    JOIN fa.AssetGroup AS g ON g.Id = ISNULL(c.TargetAssetGroupId, c.AssetGroupId)
    JOIN fa.AssetGroupBook AS gb ON gb.AssetGroupId = g.Id AND gb.BookCode = @BookCode
    JOIN fa.DepreciationProfile AS pr ON pr.Id = gb.DepreciationProfileId
    LEFT JOIN fa.AssetClassification AS cl ON cl.Id = ISNULL(c.TargetClassificationId, g.DefaultClassificationId)
    WHERE c.CompanyId = @CompanyId AND c.Status IN (1, 2) AND c.AccumulatedAmount > c.SettledAmount
    ORDER BY CASE WHEN c.EstimatedCommissioningDate IS NULL THEN 1 ELSE 0 END, c.EstimatedCommissioningDate, c.Number;
END;
