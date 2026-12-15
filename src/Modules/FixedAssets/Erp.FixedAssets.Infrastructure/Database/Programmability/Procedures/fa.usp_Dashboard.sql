CREATE OR ALTER PROCEDURE fa.usp_Dashboard
    @CompanyId  int,
    @AsOf       date
AS
BEGIN
    -- Tabloul de bord al mijloacelor fixe (02.15 M7 3.5; pasul M7.7a; macheta m7-07) la o data, pe regimul contabil, fara obiectele de inventar (natura 5).
    -- Setul 1: indicatorii (fisele in evidenta, valoarea bruta si neta, amortizarea lunii si starea AML-ului ei, investitiile in curs, obiectele in folosinta
    -- si persoanele lor). Setul 2: valoarea bruta si neta pe grupe. Setul 3: amortizarea pe ultimele 7 luni (jurnalul; luna fara AML validat = estimarea
    -- din planul curent). Setul 4: sarcinile (fise fara PIF de peste 30 de zile, bunuri mutate neconfirmate, obiecte neconfirmate in anul datei, predari
    -- la plecare deschise, garantii care expira in 90 de zile, amortizate complet inca in evidenta, inventarul in desfasurare, contracte de bunuri ale
    -- tertilor care expira in 90 de zile).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Month date = DATEFROMPARTS(YEAR(@AsOf), MONTH(@AsOf), 1);
    DECLARE @First date = DATEADD(MONTH, -6, @Month);

    DECLARE @Assets TABLE (AssetId bigint NOT NULL PRIMARY KEY, AssetGroupId int NOT NULL, Gross decimal(19,2) NOT NULL, Net decimal(19,2) NOT NULL);
    INSERT INTO @Assets (AssetId, AssetGroupId, Gross, Net)
    SELECT a.Id, a.AssetGroupId, SUM(l.GrossDelta), SUM(l.GrossDelta - l.DepreciationDelta - l.ImpairmentDelta)
    FROM fa.AssetLedger AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    WHERE a.CompanyId = @CompanyId AND l.BookCode = 'BOOK' AND l.PeriodDate <= @Month AND g.Nature <> 5
    GROUP BY a.Id, a.AssetGroupId
    HAVING SUM(l.GrossDelta) <> 0;

    DECLARE @InUse TABLE (RecordId bigint NOT NULL PRIMARY KEY, EmployeeId int NULL, Quantity decimal(19,6) NOT NULL, Value decimal(19,2) NOT NULL);
    INSERT INTO @InUse (RecordId, EmployeeId, Quantity, Value)
    SELECT r.Id, r.EmployeeId, SUM(m.QuantityDelta), SUM(m.ValueDelta)
    FROM fa.InUseRecord AS r
    JOIN fa.InUseMovement AS m ON m.InUseRecordId = r.Id AND m.MovementDate <= @AsOf
    WHERE r.CompanyId = @CompanyId
    GROUP BY r.Id, r.EmployeeId
    HAVING SUM(m.QuantityDelta) <> 0;

    SELECT (SELECT COUNT(*) FROM @Assets) AS AssetCount,
           ISNULL((SELECT SUM(Gross) FROM @Assets), 0) AS Gross,
           ISNULL((SELECT SUM(Net) FROM @Assets), 0) AS Net,
           (SELECT CONVERT(decimal(9,2), (SUM(Gross) - SUM(Net)) * 100.0 / NULLIF(SUM(Gross), 0)) FROM @Assets) AS WearPercent,
           ISNULL((SELECT SUM(l.DepreciationDelta) FROM fa.AssetLedger AS l JOIN fa.Asset AS a ON a.Id = l.AssetId JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
                   WHERE a.CompanyId = @CompanyId AND l.BookCode = 'BOOK' AND l.PeriodDate = @Month AND l.MovementType = 'DEPRECIATION' AND g.Nature <> 5), 0)
               AS MonthDepreciation,
           (SELECT TOP (1) Status FROM fa.DepreciationRun WHERE CompanyId = @CompanyId AND PeriodMonth = @Month AND Status IN (1, 3) ORDER BY Status DESC, Id DESC)
               AS RunStatus,
           (SELECT COUNT(*) FROM fa.ConstructionInProgress WHERE CompanyId = @CompanyId AND Status IN (1, 2) AND StartDate <= @AsOf) AS ConstructionCount,
           ISNULL((SELECT SUM(AccumulatedAmount - SettledAmount) FROM fa.ConstructionInProgress
                   WHERE CompanyId = @CompanyId AND Status IN (1, 2) AND StartDate <= @AsOf), 0) AS ConstructionAmount,
           ISNULL((SELECT SUM(Value) FROM @InUse), 0) AS InUseValue,
           (SELECT COUNT(DISTINCT EmployeeId) FROM @InUse WHERE EmployeeId IS NOT NULL) AS InUsePersons;

    SELECT g.Code AS GroupCode, g.Name AS GroupName, SUM(x.Gross) AS Gross, SUM(x.Net) AS Net
    FROM @Assets AS x
    JOIN fa.AssetGroup AS g ON g.Id = x.AssetGroupId
    GROUP BY g.Code, g.Name
    ORDER BY SUM(x.Net) DESC, g.Code;

    WITH months AS (
        SELECT @First AS PeriodMonth
        UNION ALL SELECT DATEADD(MONTH, 1, PeriodMonth) FROM months WHERE PeriodMonth < @Month
    )
    SELECT m.PeriodMonth,
           ISNULL(actual.Amount, 0) AS Amount,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM fa.DepreciationRun WHERE CompanyId = @CompanyId AND PeriodMonth = m.PeriodMonth AND Status = 3) THEN 0 ELSE 1 END AS bit)
               AS IsEstimate,
           ISNULL(plannedAmount.Amount, 0) AS Planned
    FROM months AS m
    OUTER APPLY (SELECT SUM(l.DepreciationDelta) AS Amount
                 FROM fa.AssetLedger AS l JOIN fa.Asset AS a ON a.Id = l.AssetId JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
                 WHERE a.CompanyId = @CompanyId AND l.BookCode = 'BOOK' AND l.PeriodDate = m.PeriodMonth AND l.MovementType = 'DEPRECIATION'
                   AND g.Nature <> 5) AS actual
    OUTER APPLY (SELECT SUM(s.Amount) AS Amount
                 FROM fa.DepreciationSchedule AS s JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId JOIN fa.Asset AS a ON a.Id = b.AssetId
                 WHERE a.CompanyId = @CompanyId AND b.BookCode = 'BOOK' AND s.PeriodMonth = m.PeriodMonth AND s.IsCurrent = 1 AND s.IsSuspended = 0
                   AND a.Status IN (2, 4)) AS plannedAmount
    ORDER BY m.PeriodMonth
    OPTION (MAXRECURSION 12);

    SELECT
        (SELECT COUNT(*) FROM fa.Asset WHERE CompanyId = @CompanyId AND Status = 1 AND IntakeDate < DATEADD(DAY, -30, @AsOf)) AS AwaitingCommissioning,
        (SELECT COUNT(*) FROM fa.AssetTransferLine AS l JOIN fa.AssetTransfer AS t ON t.Id = l.AssetTransferId
         WHERE t.CompanyId = @CompanyId AND t.Status = 3 AND t.RequiresReceipt = 1 AND l.ReceivedAt IS NULL) AS UnconfirmedTransfers,
        (SELECT COUNT(*) FROM @InUse AS u
         WHERE u.EmployeeId IS NOT NULL AND u.Quantity > 0
           AND NOT EXISTS (SELECT 1 FROM fa.InUseReceiptConfirmation AS c WHERE c.InUseRecordId = u.RecordId AND c.ConfirmYear = YEAR(@AsOf)))
            AS UnconfirmedInUse,
        (SELECT COUNT(*) FROM fa.EmployeeHandover WHERE CompanyId = @CompanyId AND Status = 1) AS OpenHandovers,
        (SELECT COUNT(*) FROM fa.Asset WHERE CompanyId = @CompanyId AND Status IN (1, 2, 3, 4) AND WarrantyUntil BETWEEN @AsOf AND DATEADD(DAY, 90, @AsOf))
            AS WarrantiesExpiring,
        (SELECT COUNT(*) FROM @Assets AS x JOIN fa.Asset AS a ON a.Id = x.AssetId WHERE x.Net = 0 AND a.Status IN (2, 4)) AS FullyDepreciated,
        (SELECT TOP (1) Number FROM fa.AssetCount WHERE CompanyId = @CompanyId AND Status IN (1, 2, 3) ORDER BY Id DESC) AS OpenCountNumber,
        (SELECT TOP (1) Id FROM fa.AssetCount WHERE CompanyId = @CompanyId AND Status IN (1, 2, 3) ORDER BY Id DESC) AS OpenCountId,
        (SELECT COUNT(*) FROM fa.ThirdPartyAsset WHERE CompanyId = @CompanyId AND Status = 1 AND ContractEnd BETWEEN @AsOf AND DATEADD(DAY, 90, @AsOf))
            AS ContractsExpiring;
END;
