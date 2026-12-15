CREATE OR ALTER PROCEDURE fa.usp_AssetReport_Intakes
    @CompanyId  int,
    @DateFrom   date,
    @DateTo     date
AS
BEGIN
    -- Raportul „Intrari in perioada” (02.15 M2 10; pasul M2.7f), pe mod de obtinere si grupa: fisele si valoarea de intrare pe regimul contabil (randurile
    -- INTAKE din jurnal ale intrarii). O intrare conteaza la data contabila; stornarea ei scade la data stornarii, deci o intrare stornata in aceeasi perioada
    -- nu mai apare. Preluarea initiala (MFI-INI) e sold de deschidere, nu intrare in perioada, si nu intra in raport.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    CREATE TABLE #M (AcquisitionModeId int NOT NULL, AssetGroupId int NOT NULL, Assets int NOT NULL, Value decimal(19,4) NOT NULL);

    INSERT INTO #M (AcquisitionModeId, AssetGroupId, Assets, Value)
    SELECT ai.AcquisitionModeId, a.AssetGroupId, 1, ISNULL(v.GrossValue, 0)
    FROM fa.AssetIntake AS ai
    JOIN core.TransactionType AS t ON t.Id = ai.TransactionTypeId
    JOIN fa.AssetIntakeLine AS il ON il.AssetIntakeId = ai.Id
    JOIN fa.Asset AS a ON a.Id = il.AssetId
    OUTER APPLY (
        SELECT SUM(g.GrossDelta) AS GrossValue
        FROM fa.AssetLedger AS g
        WHERE g.DocumentType = 'FixedAssets.AssetIntake' AND g.DocumentId = ai.Id AND g.DocumentLineId = il.Id AND g.BookCode = 'BOOK'
          AND g.MovementType = 'INTAKE' AND g.GrossDelta > 0
    ) AS v
    WHERE ai.CompanyId = @CompanyId AND ai.Status IN (2, 3) AND t.Code <> 'MFI-INI' AND ai.AccountingDate BETWEEN @DateFrom AND @DateTo;

    INSERT INTO #M (AcquisitionModeId, AssetGroupId, Assets, Value)
    SELECT ai.AcquisitionModeId, a.AssetGroupId, -1, -ISNULL(v.GrossValue, 0)
    FROM fa.AssetIntake AS ai
    JOIN core.TransactionType AS t ON t.Id = ai.TransactionTypeId
    JOIN fa.AssetIntakeLine AS il ON il.AssetIntakeId = ai.Id
    JOIN fa.Asset AS a ON a.Id = il.AssetId
    OUTER APPLY (
        SELECT SUM(g.GrossDelta) AS GrossValue
        FROM fa.AssetLedger AS g
        WHERE g.DocumentType = 'FixedAssets.AssetIntake' AND g.DocumentId = ai.Id AND g.DocumentLineId = il.Id AND g.BookCode = 'BOOK'
          AND g.MovementType = 'INTAKE' AND g.GrossDelta > 0
    ) AS v
    WHERE ai.CompanyId = @CompanyId AND ai.Status = 3 AND t.Code <> 'MFI-INI' AND ai.ReversalDate BETWEEN @DateFrom AND @DateTo;

    SELECT m.Code AS AcquisitionModeCode, m.Name AS AcquisitionModeName, g.Code AS AssetGroupCode, g.Name AS AssetGroupName,
           SUM(x.Assets) AS Assets, SUM(x.Value) AS Value
    FROM #M AS x
    JOIN fa.AcquisitionMode AS m ON m.Id = x.AcquisitionModeId
    JOIN fa.AssetGroup AS g ON g.Id = x.AssetGroupId
    GROUP BY m.Code, m.Name, g.Code, g.Name
    HAVING SUM(x.Assets) <> 0 OR SUM(x.Value) <> 0
    ORDER BY m.Code, g.Code;
END;
