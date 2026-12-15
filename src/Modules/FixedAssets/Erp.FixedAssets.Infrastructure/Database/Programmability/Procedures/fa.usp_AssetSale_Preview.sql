CREATE OR ALTER PROCEDURE fa.usp_AssetSale_Preview
    @CompanyId  int,
    @AssetId    bigint,
    @Date       date
AS
BEGIN
    -- Panoul fisei din factura FV-MF (02.15 M5 3.2 pasul 2, pasul M5.3): valorile estimate la data facturii pe fiecare regim, ca la ciorna iesirii
    -- (fa.usp_AssetDisposal_Get): soldul plus cota lunilor planului curent pana la luna iesirii inca neinregistrate. Fisa si componentele ei active
    -- (ies impreuna), insumate. Fisa inexistenta (65015).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Number nvarchar(30) = (SELECT InventoryNumber FROM fa.Asset WHERE Id = @AssetId AND CompanyId = @CompanyId);
    IF @Number IS NULL
        THROW 65015, N'Fișa nu există în firma curentă.', 1;
    DECLARE @Month date = DATEFROMPARTS(YEAR(@Date), MONTH(@Date), 1);

    SELECT @AssetId AS AssetId, @Number AS InventoryNumber, v.BookCode, SUM(v.GrossValue) AS GrossValue,
           SUM(v.AccumulatedDepreciation + ISNULL(x.Amount, 0)) AS AccumulatedDepreciation, SUM(ISNULL(x.Amount, 0)) AS ExitDepreciation,
           SUM(v.Impairment) AS Impairment, SUM(v.RevaluationReserve) AS RevaluationReserve,
           SUM(v.GrossValue - v.AccumulatedDepreciation - ISNULL(x.Amount, 0) - v.Impairment) AS NetValue,
           -- Clasificarea imobilului pentru regimul TVA propus pe FV-MF (raspunsul 13, plan 5.1), a fisei vandute (nu a componentelor).
           MAX(CASE WHEN a.Id = @AssetId THEN a.PropertyVatClass END) AS PropertyVatClass,
           CAST(MAX(CASE WHEN a.Id = @AssetId THEN CAST(a.PropertyVatOption AS tinyint) ELSE 0 END) AS bit) AS PropertyVatOption
    FROM fa.Asset AS a
    JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = a.Id
    JOIN fa.AssetBook AS b ON b.AssetId = a.Id AND b.BookCode = v.BookCode
    OUTER APPLY (SELECT SUM(s.Amount) AS Amount
                 FROM fa.DepreciationSchedule AS s
                 WHERE s.AssetBookId = b.Id AND s.IsCurrent = 1 AND s.PeriodMonth <= @Month AND s.IsSuspended = 0 AND s.Amount > 0
                   AND a.Status IN (2, 3, 4) AND (b.IsSuspended = 0 OR b.SuspendedFrom > s.PeriodMonth)
                   AND NOT EXISTS (SELECT 1 FROM fa.AssetLedger AS g
                                   WHERE g.AssetId = a.Id AND g.BookCode = b.BookCode AND g.PeriodDate = s.PeriodMonth AND g.MovementType = 'DEPRECIATION'
                                   GROUP BY g.AssetId
                                   HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0)) AS x
    WHERE a.CompanyId = @CompanyId AND (a.Id = @AssetId OR (a.ParentAssetId = @AssetId AND a.Status IN (1, 2, 3, 4)))
    GROUP BY v.BookCode
    ORDER BY v.BookCode;
END;
