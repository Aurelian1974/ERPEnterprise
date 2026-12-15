CREATE OR ALTER PROCEDURE fa.usp_DepreciationSchedule_Get
    @CompanyId  int,
    @AssetId    bigint
AS
BEGIN
    -- Planul de amortizare al unei fise (02.15 M3 3.1, ecranul m3-02; pasul M3.2): lunile planului curent pe regimuri, cu amortizarea realizata in
    -- luna din jurnal (fisa lunara validata), si versiunile planului (cand, din ce document, cate luni, suma).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT b.BookCode, s.PeriodMonth, s.MonthNo, s.PlanVersion, s.OpeningNet, s.Amount, s.ClosingNet, s.MethodPhase, s.IsSuspended, s.Units,
           r.Realized
    FROM fa.DepreciationSchedule AS s
    JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    OUTER APPLY (
        SELECT SUM(g.DepreciationDelta) AS Realized
        FROM fa.AssetLedger AS g
        WHERE g.AssetId = b.AssetId AND g.BookCode = b.BookCode AND g.MovementType = 'DEPRECIATION' AND g.PeriodDate = s.PeriodMonth
    ) AS r
    WHERE a.Id = @AssetId AND a.CompanyId = @CompanyId AND s.IsCurrent = 1
    ORDER BY b.BookCode, s.PeriodMonth;

    SELECT b.BookCode, s.PlanVersion, MIN(s.PeriodMonth) AS FromMonth, MAX(s.PeriodMonth) AS ToMonth, COUNT(*) AS Months, SUM(s.Amount) AS Amount,
           MIN(s.CreatedAt) AS CreatedAt, MIN(s.SourceDocumentType) AS SourceDocumentType, MIN(s.SourceDocumentId) AS SourceDocumentId,
           CAST(MAX(CAST(s.IsCurrent AS tinyint)) AS bit) AS HasCurrentRows
    FROM fa.DepreciationSchedule AS s
    JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    WHERE a.Id = @AssetId AND a.CompanyId = @CompanyId
    GROUP BY b.BookCode, s.PlanVersion
    ORDER BY b.BookCode, s.PlanVersion DESC;
END;
