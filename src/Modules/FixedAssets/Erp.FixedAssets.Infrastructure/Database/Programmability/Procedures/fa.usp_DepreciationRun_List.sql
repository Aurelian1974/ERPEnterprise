CREATE OR ALTER PROCEDURE fa.usp_DepreciationRun_List
    @CompanyId  int,
    @Year       int = NULL
AS
BEGIN
    -- Fisele de amortizare lunare ale firmei (02.15 M3 3.2; pasul M3.4), cele mai noi intai, optional pe un an.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.PeriodMonth, r.Number, r.Status, r.BookAmount, r.TaxAmount, r.IfrsAmount, r.SurplusAmount, r.AssetCount,
           (SELECT COUNT(*) FROM fa.DepreciationRunException AS e WHERE e.DepreciationRunId = r.Id) AS ExceptionCount, r.GeneratedAt, r.ValidatedAt
    FROM fa.DepreciationRun AS r
    WHERE r.CompanyId = @CompanyId AND (@Year IS NULL OR YEAR(r.PeriodMonth) = @Year)
    ORDER BY r.PeriodMonth DESC, r.Id DESC;
END;
