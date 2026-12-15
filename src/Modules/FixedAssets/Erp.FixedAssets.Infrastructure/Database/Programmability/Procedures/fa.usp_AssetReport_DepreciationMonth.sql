CREATE OR ALTER PROCEDURE fa.usp_AssetReport_DepreciationMonth
    @CompanyId    int,
    @PeriodMonth  date,
    @BookCode     varchar(4) = 'BOOK'
AS
BEGIN
    -- Raportul „Amortizarea lunii, comparativ cu luna anterioara” (02.15 M3 10; pasul M3.9): amortizarea inregistrata (neta de stornari) din jurnalul de
    -- valori pe grupa, luna ceruta si luna anterioara, cu numarul fiselor amortizate in fiecare. Diferenta o calculeaza aplicatia.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Previous date = DATEADD(MONTH, -1, @PeriodMonth);

    WITH PerAsset AS (
        SELECT l.AssetId, l.PeriodDate, SUM(l.DepreciationDelta) AS Amount
        FROM fa.AssetLedger AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE a.CompanyId = @CompanyId AND l.BookCode = @BookCode AND l.MovementType = 'DEPRECIATION' AND l.PeriodDate IN (@Previous, @PeriodMonth)
        GROUP BY l.AssetId, l.PeriodDate
        HAVING SUM(l.DepreciationDelta) <> 0
    )
    SELECT g.Id AS AssetGroupId, g.Code AS AssetGroupCode, g.Name AS AssetGroupName,
           ISNULL(SUM(CASE WHEN p.PeriodDate = @PeriodMonth THEN p.Amount END), 0) AS CurrentAmount,
           COUNT(CASE WHEN p.PeriodDate = @PeriodMonth THEN 1 END) AS CurrentAssets,
           ISNULL(SUM(CASE WHEN p.PeriodDate = @Previous THEN p.Amount END), 0) AS PreviousAmount,
           COUNT(CASE WHEN p.PeriodDate = @Previous THEN 1 END) AS PreviousAssets
    FROM PerAsset AS p
    JOIN fa.Asset AS a ON a.Id = p.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    GROUP BY g.Id, g.Code, g.Name
    ORDER BY g.Code;
END;
