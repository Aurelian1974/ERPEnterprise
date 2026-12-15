CREATE OR ALTER PROCEDURE fa.usp_AssetReport_FullyDepreciated
    @CompanyId  int,
    @BookCode   varchar(4) = 'BOOK'
AS
BEGIN
    -- Raportul „Fise amortizate complet, inca in folosinta” (02.15 M3 10; pasul M3.9): fisele in starea 4 (neiesite), cu valoarea de intrare si amortizarea
    -- cumulata pe regim din jurnalul de valori, ultima luna amortizata, locul si responsabilul curent; cele amortizate de mai mult timp, intai.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id, a.InventoryNumber, a.Name, g.Code AS AssetGroupCode, a.CommissioningDate, v.LastDepreciatedMonth, ISNULL(v.Gross, 0) AS Gross,
           ISNULL(v.Depreciation, 0) AS Depreciation, l.Name AS LocationName,
           CASE WHEN e.Id IS NOT NULL THEN CONCAT(e.FirstName, N' ', e.LastName) END AS ResponsibleName
    FROM fa.Asset AS a
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    OUTER APPLY (
        SELECT SUM(x.GrossDelta) AS Gross, SUM(x.DepreciationDelta) AS Depreciation,
               (SELECT MAX(d.PeriodDate) FROM (SELECT y.PeriodDate FROM fa.AssetLedger AS y
                    WHERE y.AssetId = a.Id AND y.BookCode = @BookCode AND y.MovementType = 'DEPRECIATION'
                    GROUP BY y.PeriodDate HAVING SUM(y.DepreciationDelta) <> 0) AS d) AS LastDepreciatedMonth
        FROM fa.AssetLedger AS x WHERE x.AssetId = a.Id AND x.BookCode = @BookCode
    ) AS v
    OUTER APPLY (SELECT TOP (1) p.LocationId, p.ResponsibleEmployeeId FROM fa.AssetPlacement AS p WHERE p.AssetId = a.Id AND p.ValidTo IS NULL) AS pl
    LEFT JOIN core.Location AS l ON l.Id = pl.LocationId
    LEFT JOIN core.Employee AS e ON e.Id = pl.ResponsibleEmployeeId
    WHERE a.CompanyId = @CompanyId AND a.Status = 4
    ORDER BY v.LastDepreciatedMonth, a.InventoryNumberKey;
END;
