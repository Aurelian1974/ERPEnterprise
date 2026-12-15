CREATE OR ALTER PROCEDURE fa.usp_AssetReport_Sheet
    @CompanyId  int,
    @AssetId    bigint,
    @BookCode   varchar(4) = 'BOOK'
AS
BEGIN
    -- Fisa mijlocului fix tipizata (Cod 14-2-2, OMFP 2634/2015; 02.15 M7 3.5; pasul M7.4; ecranul m7-04). Setul 1: identificarea (grupa si contul,
    -- clasificarea, documentul de intrare si furnizorul, PIF, valoarea de intrare, durata si metoda regimului, locul si responsabilul curente, seria,
    -- anul fabricatiei). Setul 2: componentele. Setul 3: operatiile din jurnalul regimului, pe document (amortizarea lunara se aduna pe an, in
    -- aplicatie), cu data si numarul documentului. Fara rand: fisa nu e a firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id AS AssetId, a.InventoryNumber, a.Name, a.Status, g.Code AS AssetGroupCode, g.AssetAccountCode, c.Code AS ClassificationCode,
           c.Name AS ClassificationName, a.IntakeDate, a.CommissioningDate, a.DisposalDate, a.SerialNumber, a.ManufactureYear,
           i.Number AS IntakeNumber, i.AccountingDate AS IntakeAccountingDate, i.SourceDocumentRef AS IntakeSourceRef, s.Name AS SupplierName,
           pc.Number AS CommissioningNumber, b.UsefulLifeMonths, dp.Name AS DepreciationProfileName, dp.Method AS DepreciationMethod,
           (SELECT ISNULL(SUM(l.GrossDelta), 0) FROM fa.AssetLedger AS l
            WHERE l.AssetId = a.Id AND l.BookCode = @BookCode AND l.MovementType = 'INTAKE') AS IntakeValue,
           loc.Name AS LocationName, CONCAT(e.LastName, N' ', e.FirstName) AS ResponsibleName
    FROM fa.Asset AS a
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN fa.AssetClassification AS c ON c.Id = a.ClassificationId
    LEFT JOIN core.Partner AS s ON s.Id = a.SupplierPartnerId
    LEFT JOIN fa.AssetBook AS b ON b.AssetId = a.Id AND b.BookCode = @BookCode
    LEFT JOIN fa.DepreciationProfile AS dp ON dp.Id = b.DepreciationProfileId
    OUTER APPLY (SELECT TOP (1) ai.Number, ai.AccountingDate, ai.SourceDocumentRef
                 FROM fa.AssetIntakeLine AS il JOIN fa.AssetIntake AS ai ON ai.Id = il.AssetIntakeId
                 WHERE il.AssetId = a.Id AND ai.Status IN (2, 3) ORDER BY ai.Id) AS i
    OUTER APPLY (SELECT TOP (1) pc0.Number
                 FROM fa.AssetCommissioningLine AS cl JOIN fa.AssetCommissioning AS pc0 ON pc0.Id = cl.AssetCommissioningId
                 WHERE cl.AssetId = a.Id AND pc0.Number IS NOT NULL ORDER BY pc0.Id DESC) AS pc
    OUTER APPLY (SELECT TOP (1) p.LocationId, p.ResponsibleEmployeeId FROM fa.AssetPlacement AS p
                 WHERE p.AssetId = a.Id ORDER BY p.ValidFrom DESC, p.Id DESC) AS pl
    LEFT JOIN core.Location AS loc ON loc.Id = pl.LocationId
    LEFT JOIN core.Employee AS e ON e.Id = pl.ResponsibleEmployeeId
    WHERE a.Id = @AssetId AND a.CompanyId = @CompanyId;

    SELECT a.InventoryNumber, a.Name, a.Status
    FROM fa.Asset AS a
    WHERE a.ParentAssetId = @AssetId AND a.CompanyId = @CompanyId
    ORDER BY a.ComponentNo;

    SELECT l.PeriodDate, l.MovementType, l.DocumentType, l.DocumentId, d.Number AS DocumentNumber, COALESCE(d.DocumentDate, l.PeriodDate) AS DocumentDate,
           SUM(l.GrossDelta) AS GrossDelta, SUM(l.DepreciationDelta) AS DepreciationDelta, SUM(l.ImpairmentDelta) AS ImpairmentDelta,
           MIN(l.Id) AS FirstId
    FROM fa.AssetLedger AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    OUTER APPLY (
        SELECT Number, AccountingDate AS DocumentDate FROM fa.AssetIntake WHERE l.DocumentType = 'FixedAssets.AssetIntake' AND Id = l.DocumentId
        UNION ALL SELECT Number, DocumentDate FROM fa.AssetDisposal WHERE l.DocumentType = 'FixedAssets.AssetDisposal' AND Id = l.DocumentId
        UNION ALL SELECT Number, DocumentDate FROM fa.AssetTransfer WHERE l.DocumentType = 'FixedAssets.AssetTransfer' AND Id = l.DocumentId
        UNION ALL SELECT Number, DocumentDate FROM fa.AssetValueChange WHERE l.DocumentType = 'FixedAssets.AssetValueChange' AND Id = l.DocumentId
        UNION ALL SELECT Number, DocumentDate FROM fa.AssetConservation WHERE l.DocumentType = 'FixedAssets.AssetConservation' AND Id = l.DocumentId
        UNION ALL SELECT Number, DocumentDate FROM fa.AssetRestructure WHERE l.DocumentType = 'FixedAssets.AssetRestructure' AND Id = l.DocumentId
        UNION ALL SELECT Number, EOMONTH(PeriodMonth) FROM fa.DepreciationRun WHERE l.DocumentType = 'FixedAssets.DepreciationRun' AND Id = l.DocumentId
    ) AS d
    WHERE l.AssetId = @AssetId AND a.CompanyId = @CompanyId AND l.BookCode = @BookCode
    GROUP BY l.PeriodDate, l.MovementType, l.DocumentType, l.DocumentId, d.Number, d.DocumentDate
    ORDER BY MIN(l.Id);
END;
