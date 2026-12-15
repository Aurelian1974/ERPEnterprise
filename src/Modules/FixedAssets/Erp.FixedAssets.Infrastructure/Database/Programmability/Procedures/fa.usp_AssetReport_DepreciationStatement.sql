CREATE OR ALTER PROCEDURE fa.usp_AssetReport_DepreciationStatement
    @CompanyId     int,
    @BookCode      varchar(4),
    @PeriodMonth   date,
    @AssetGroupId  int = NULL
AS
BEGIN
    -- Situatia amortizarii (02.15 M7 3.5; pasul M7.4): pe fisa, amortizarea lunii (miscarile DEPRECIATION ale lunii, nete de stornari), a anului pana la
    -- luna inclusiv, amortizarea cumulata si valoarea bruta la sfarsitul lunii, din jurnal; grupa curenta a fisei (filtrul optional). Fisele fara sold si
    -- fara amortizare in an lipsesc. Totalurile pe grupa le face aplicatia.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @YearStart date = DATEFROMPARTS(YEAR(@PeriodMonth), 1, 1);

    WITH PerAsset AS (
        SELECT l.AssetId,
               SUM(CASE WHEN l.MovementType = 'DEPRECIATION' AND l.PeriodDate = @PeriodMonth THEN l.DepreciationDelta ELSE 0 END) AS MonthAmount,
               SUM(CASE WHEN l.MovementType = 'DEPRECIATION' AND l.PeriodDate >= @YearStart THEN l.DepreciationDelta ELSE 0 END) AS YearAmount,
               SUM(l.DepreciationDelta) AS Accumulated,
               SUM(l.GrossDelta) AS GrossValue,
               SUM(l.ImpairmentDelta) AS Impairment
        FROM fa.AssetLedger AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE a.CompanyId = @CompanyId AND l.BookCode = @BookCode AND l.PeriodDate <= @PeriodMonth
          AND (@AssetGroupId IS NULL OR a.AssetGroupId = @AssetGroupId)
        GROUP BY l.AssetId
    )
    SELECT a.Id AS AssetId, a.InventoryNumber, a.Name, g.Id AS AssetGroupId, g.Code AS AssetGroupCode, g.Name AS AssetGroupName, a.CommissioningDate,
           p.GrossValue, p.MonthAmount, p.YearAmount, p.Accumulated, p.GrossValue - p.Accumulated - p.Impairment AS NetValue
    FROM PerAsset AS p
    JOIN fa.Asset AS a ON a.Id = p.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    WHERE g.Nature <> 5 AND (p.GrossValue <> 0 OR p.Accumulated <> 0 OR p.YearAmount <> 0)
    ORDER BY g.Code, a.InventoryNumber
    OPTION (RECOMPILE);
END;
