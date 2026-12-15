CREATE OR ALTER PROCEDURE fa.usp_AssetReport_GroupBalance
    @CompanyId  int,
    @BookCode   varchar(4),
    @FromMonth  date,
    @ToMonth    date
AS
BEGIN
    -- Balanta pe grupe (02.15 M7 3.5; pasul M7.4; ecranul m7-05): pentru brut, amortizare si depreciere, soldul inainte de @FromMonth, intrarile
    -- (miscarile pozitive) si iesirile (miscarile negative, cu semn pozitiv) din @FromMonth..@ToMonth si soldul final, pe grupa in care era fisa
    -- (fa.tvf_AssetLedgerGroup; reclasificarea apare ca iesire dintr-o grupa si intrare in alta). Fara grupele obiectelor de inventar (natura 5).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT g.Id AS AssetGroupId, g.Code AS AssetGroupCode, g.Name AS AssetGroupName, g.Nature, g.AssetAccountCode, g.DepreciationAccountCode,
           g.ImpairmentAccountCode,
           SUM(CASE WHEN l.PeriodDate < @FromMonth THEN l.GrossDelta ELSE 0 END) AS GrossOpening,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.GrossDelta > 0 THEN l.GrossDelta ELSE 0 END) AS GrossIncrease,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.GrossDelta < 0 THEN -l.GrossDelta ELSE 0 END) AS GrossDecrease,
           SUM(l.GrossDelta) AS GrossClosing,
           SUM(CASE WHEN l.PeriodDate < @FromMonth THEN l.DepreciationDelta ELSE 0 END) AS DepreciationOpening,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.DepreciationDelta > 0 THEN l.DepreciationDelta ELSE 0 END) AS DepreciationIncrease,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.DepreciationDelta < 0 THEN -l.DepreciationDelta ELSE 0 END) AS DepreciationDecrease,
           SUM(l.DepreciationDelta) AS DepreciationClosing,
           SUM(CASE WHEN l.PeriodDate < @FromMonth THEN l.ImpairmentDelta ELSE 0 END) AS ImpairmentOpening,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.ImpairmentDelta > 0 THEN l.ImpairmentDelta ELSE 0 END) AS ImpairmentIncrease,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.ImpairmentDelta < 0 THEN -l.ImpairmentDelta ELSE 0 END) AS ImpairmentDecrease,
           SUM(l.ImpairmentDelta) AS ImpairmentClosing,
           COUNT(DISTINCT l.AssetId) AS Assets
    FROM fa.tvf_AssetLedgerGroup(@CompanyId, @BookCode, @ToMonth) AS l
    JOIN fa.AssetGroup AS g ON g.Id = l.AssetGroupId
    WHERE g.Nature <> 5
    GROUP BY g.Id, g.Code, g.Name, g.Nature, g.AssetAccountCode, g.DepreciationAccountCode, g.ImpairmentAccountCode
    HAVING SUM(l.GrossDelta) <> 0 OR SUM(l.DepreciationDelta) <> 0 OR SUM(l.ImpairmentDelta) <> 0
        OR SUM(CASE WHEN l.PeriodDate >= @FromMonth THEN ABS(l.GrossDelta) + ABS(l.DepreciationDelta) + ABS(l.ImpairmentDelta) ELSE 0 END) <> 0
    ORDER BY g.AssetAccountCode, g.Code
    OPTION (RECOMPILE);
END;
