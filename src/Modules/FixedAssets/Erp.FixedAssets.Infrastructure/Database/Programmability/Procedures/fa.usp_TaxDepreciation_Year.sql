CREATE OR ALTER PROCEDURE fa.usp_TaxDepreciation_Year
    @CompanyId     int,
    @Year          int,
    @ThroughMonth  tinyint = 12
AS
BEGIN
    -- Contabil vs fiscal (02.15 M3 3.6; pasul M3.7): lunile de referinta ale anului pana la @ThroughMonth inclusiv (D100 cumulat pe trimestru, D101 pe an),
    -- pe fisa, din fa.vw_TaxDepreciationDifferences, cu grupa si fisa pentru afisare; lunile fara amortizare neta pe niciun regim nu apar.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @From date = DATEFROMPARTS(@Year, 1, 1);
    DECLARE @To date = DATEFROMPARTS(@Year, @ThroughMonth, 1);

    SELECT v.AssetId, a.InventoryNumber, a.Name, v.AssetGroupId, g.Code AS AssetGroupCode, g.Name AS AssetGroupName, v.PeriodMonth, v.BookAmount, v.TaxAmount,
           v.MonthlyCap, v.NonDeductibleShare
    FROM fa.vw_TaxDepreciationDifferences AS v
    JOIN fa.Asset AS a ON a.Id = v.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = v.AssetGroupId
    WHERE v.CompanyId = @CompanyId AND v.PeriodMonth BETWEEN @From AND @To AND (v.BookAmount <> 0 OR v.TaxAmount <> 0)
    ORDER BY g.Code, a.InventoryNumberKey, v.PeriodMonth;
END;
