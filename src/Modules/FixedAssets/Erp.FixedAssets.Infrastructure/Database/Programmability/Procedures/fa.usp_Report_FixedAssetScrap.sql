CREATE OR ALTER PROCEDURE fa.usp_Report_FixedAssetScrap
    @CompanyId  int,
    @FromMonth  date,
    @ToMonth    date
AS
BEGIN
    -- Coloana „din care dezmembrari si casari” a F40 pentru o coloana filtrata pe centrul de cost (functia DC, C5 3.5; plan 5.1): reducerea brutului prin
    -- iesirile de casare validate ale lunilor perioadei (net de stornari), pe contul grupei din fa.tvf_AssetLedgerGroup si pe centrul de cost al liniei de
    -- casare (fa.AssetDisposalLine.CostCenterId, locul fisei la iesire); fara obiectele de inventar (natura 5).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT g.AssetAccountCode AS AccountCode, dl.CostCenterId, SUM(-l.GrossDelta) AS GrossScrapped
    FROM fa.tvf_AssetLedgerGroup(@CompanyId, 'BOOK', @ToMonth) AS l
    JOIN fa.AssetGroup AS g ON g.Id = l.AssetGroupId
    JOIN fa.AssetDisposal AS d ON l.DocumentType = 'FixedAssets.AssetDisposal' AND d.Id = l.DocumentId AND d.DisposalKind = 'SCRAP'
    LEFT JOIN fa.AssetDisposalLine AS dl ON dl.AssetDisposalId = d.Id AND dl.AssetId = l.AssetId
    WHERE g.Nature <> 5 AND l.MovementType = 'DISPOSAL' AND l.PeriodDate >= @FromMonth
    GROUP BY g.AssetAccountCode, dl.CostCenterId
    HAVING SUM(l.GrossDelta) <> 0
    ORDER BY g.AssetAccountCode
    OPTION (RECOMPILE);
END;
