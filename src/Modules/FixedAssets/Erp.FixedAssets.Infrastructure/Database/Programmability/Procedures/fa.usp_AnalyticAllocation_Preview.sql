CREATE OR ALTER PROCEDURE fa.usp_AnalyticAllocation_Preview
    @CompanyId  int,
    @Date       date
AS
BEGIN
    -- Previzualizarea notei de repartizare pe analitice (02.15 M4 3.1, pasul M4.1c): pe fiecare fisa cu sold BOOK pana la luna datei, valoarea
    -- bruta, amortizarea cumulata si deprecierea, cu analiticul de loc si gestiune la data repartizarii (fa.fn_AssetAccountAnalytic) si centrul de
    -- cost al locului. AccountAnalytic NULL = fisa nu are toate segmentele cerute (nu intra in nota; se completeaza intai locul sau gestiunea).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Month date = DATEFROMPARTS(YEAR(@Date), MONTH(@Date), 1);

    SELECT a.Id AS AssetId, a.InventoryNumber, a.Name, a.AssetGroupId, p.CostCenterId, x.AccountAnalytic,
           b.GrossValue, b.AccumulatedDepreciation, b.Impairment
    FROM fa.Asset AS a
    CROSS APPLY (
        SELECT SUM(l.GrossDelta) AS GrossValue, SUM(l.DepreciationDelta) AS AccumulatedDepreciation, SUM(l.ImpairmentDelta) AS Impairment
        FROM fa.AssetLedger AS l
        WHERE l.AssetId = a.Id AND l.BookCode = 'BOOK' AND l.PeriodDate <= @Month) AS b
    LEFT JOIN fa.fn_AssetAccountAnalytic(@CompanyId, @Date) AS x ON x.AssetId = a.Id
    OUTER APPLY (
        SELECT TOP (1) pl.CostCenterId
        FROM fa.AssetPlacement AS pl
        WHERE pl.AssetId = a.Id
        ORDER BY CASE WHEN pl.ValidFrom <= @Date THEN 0 ELSE 1 END,
                 CASE WHEN pl.ValidFrom <= @Date THEN pl.ValidFrom END DESC, pl.ValidFrom) AS p
    WHERE a.CompanyId = @CompanyId
      AND (b.GrossValue <> 0 OR b.AccumulatedDepreciation <> 0 OR b.Impairment <> 0)
    ORDER BY a.InventoryNumber;
END;
