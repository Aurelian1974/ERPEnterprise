CREATE OR ALTER PROCEDURE fa.usp_Report_FixedAssetStatement
    @CompanyId  int,
    @FromMonth  date,
    @ToMonth    date
AS
BEGIN
    -- Situatia activelor imobilizate (02.15 M7 4.2, 6; pasul M7.5) pe regimul contabil, pe conturile grupelor in care erau fisele (fa.tvf_AssetLedgerGroup),
    -- fara obiectele de inventar (natura 5): sold initial, cresteri (miscarile pozitive), reduceri (miscarile negative, pozitiv) si sold final pentru brut,
    -- amortizare si ajustari; GrossScrapped = reducerea brutului prin iesirile de casare validate (DisposalKind SCRAP, net de stornari), coloana „din care
    -- dezmembrari si casari” a formularului F40.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT g.AssetAccountCode AS AccountCode, MAX(g.DepreciationAccountCode) AS DepreciationAccountCode, MAX(g.ImpairmentAccountCode) AS ImpairmentAccountCode,
           SUM(CASE WHEN l.PeriodDate < @FromMonth THEN l.GrossDelta ELSE 0 END) AS GrossOpening,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.GrossDelta > 0 THEN l.GrossDelta ELSE 0 END) AS GrossIncreases,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.GrossDelta < 0 THEN -l.GrossDelta ELSE 0 END) AS GrossDecreases,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.MovementType = 'DISPOSAL' AND d.DisposalKind = 'SCRAP' THEN -l.GrossDelta ELSE 0 END) AS GrossScrapped,
           SUM(l.GrossDelta) AS GrossClosing,
           SUM(CASE WHEN l.PeriodDate < @FromMonth THEN l.DepreciationDelta ELSE 0 END) AS DepreciationOpening,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.DepreciationDelta > 0 THEN l.DepreciationDelta ELSE 0 END) AS DepreciationYear,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.DepreciationDelta < 0 THEN -l.DepreciationDelta ELSE 0 END) AS DepreciationDecreases,
           SUM(l.DepreciationDelta) AS DepreciationClosing,
           SUM(CASE WHEN l.PeriodDate < @FromMonth THEN l.ImpairmentDelta ELSE 0 END) AS ImpairmentOpening,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.ImpairmentDelta > 0 THEN l.ImpairmentDelta ELSE 0 END) AS ImpairmentIncreases,
           SUM(CASE WHEN l.PeriodDate >= @FromMonth AND l.ImpairmentDelta < 0 THEN -l.ImpairmentDelta ELSE 0 END) AS ImpairmentDecreases,
           SUM(l.ImpairmentDelta) AS ImpairmentClosing
    FROM fa.tvf_AssetLedgerGroup(@CompanyId, 'BOOK', @ToMonth) AS l
    JOIN fa.AssetGroup AS g ON g.Id = l.AssetGroupId
    LEFT JOIN fa.AssetDisposal AS d ON l.DocumentType = 'FixedAssets.AssetDisposal' AND d.Id = l.DocumentId
    WHERE g.Nature <> 5
    GROUP BY g.AssetAccountCode
    ORDER BY g.AssetAccountCode
    OPTION (RECOMPILE);
END;
