CREATE OR ALTER PROCEDURE fa.usp_DepreciationRun_MonthStatus
    @CompanyId    int,
    @PeriodMonth  date
AS
BEGIN
    -- Starea amortizarii unei luni (02.15 M3 6, IDepreciationStatusQuery; pasul M3.6), pentru verificarea C3 DEPRECIATION: documentul AML validat al
    -- lunii, fisele eligibile (cota din planul curent pe un regim nesuspendat al unei fise in functiune, in conservare sau amortizate complet) si cele
    -- fara amortizare in jurnal pe luna aceea (PIF sau plan refacut dupa validare: le preia recuperarea din luna urmatoare).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Eligible TABLE (AssetId bigint NOT NULL, BookCode varchar(4) COLLATE DATABASE_DEFAULT NOT NULL, PRIMARY KEY (AssetId, BookCode));
    INSERT INTO @Eligible (AssetId, BookCode)
    SELECT a.Id, b.BookCode
    FROM fa.DepreciationSchedule AS s
    JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    WHERE a.CompanyId = @CompanyId AND a.Status IN (2, 3, 4) AND s.IsCurrent = 1 AND s.PeriodMonth = @PeriodMonth AND s.Amount > 0 AND s.IsSuspended = 0;

    SELECT CAST(CASE WHEN r.Id IS NULL THEN 0 ELSE 1 END AS bit) AS IsValidated, r.Number AS RunNumber,
           (SELECT COUNT(DISTINCT AssetId) FROM @Eligible) AS EligibleAssets,
           (SELECT COUNT(DISTINCT e.AssetId)
            FROM @Eligible AS e
            WHERE NOT EXISTS (
                SELECT 1 FROM fa.AssetLedger AS g
                WHERE g.AssetId = e.AssetId AND g.BookCode = e.BookCode AND g.PeriodDate = @PeriodMonth AND g.MovementType = 'DEPRECIATION'
                HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0)) AS MissingAssets,
           ISNULL(r.BookAmount, 0) AS BookAmount, ISNULL(r.TaxAmount, 0) AS TaxAmount
    FROM (SELECT 1 AS One) AS x
    LEFT JOIN fa.DepreciationRun AS r ON r.CompanyId = @CompanyId AND r.PeriodMonth = @PeriodMonth AND r.Status = 3;
END;
