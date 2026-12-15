CREATE OR ALTER PROCEDURE fa.usp_Asset_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Fisa mijlocului fix (02.15 M2 3.1, ecranul m2-02), cu tab-urile General, Regimuri, Componente, Loc si responsabili, Istoric. Sase seturi: antetul
    -- (identitatea, incadrarea, intrarea care a adus fisa, PIF-ul), istoricul locului, regimurile cu valorile curente (fa.vw_AssetBookBalance), componentele,
    -- documentele cu efect in jurnal (pe regim) si procesele-verbale PIF. Fisa altei firme nu se vede (NULL la antet).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id, a.InventoryNumber, a.PreviousInventoryNumber, a.Name, a.ItemId, i.Code AS ItemCode, i.Name AS ItemName, a.AssetGroupId,
           g.Code AS AssetGroupCode, g.Name AS AssetGroupName, g.TrackSerialNumber, a.ClassificationId, c.Code AS ClassificationCode,
           c.Name AS ClassificationName, c.MinLifeYears, c.MaxLifeYears, m.Code AS AcquisitionModeCode, m.Name AS AcquisitionModeName, a.Status,
           a.IntakeDate, a.CommissioningDate, a.DisposalDate, a.ParentAssetId, parent.InventoryNumber AS ParentInventoryNumber, a.ComponentNo,
           a.SerialNumber, a.ManufactureYear, a.SupplierPartnerId, sp.Name AS SupplierName, a.WarrantyUntil, a.BelowThreshold, a.IsLeased, a.Notes,
           src.IntakeId, src.IntakeNumber, src.IntakeTransactionCode, src.IntakeDocumentDate, src.IntakeLineNumber, src.SourceDocumentRef,
           src.SourceDocumentType, a.RowVersion, a.PropertyVatClass, a.PropertyVatOption,
           CAST(CASE WHEN g.AssetAccountCode LIKE '211%' OR g.AssetAccountCode LIKE '212%' THEN 1 ELSE 0 END AS bit) AS IsProperty
    FROM fa.Asset AS a
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    JOIN fa.AcquisitionMode AS m ON m.Id = a.AcquisitionModeId
    LEFT JOIN fa.AssetClassification AS c ON c.Id = a.ClassificationId
    LEFT JOIN core.Item AS i ON i.Id = a.ItemId
    LEFT JOIN core.Partner AS sp ON sp.Id = a.SupplierPartnerId
    LEFT JOIN fa.Asset AS parent ON parent.Id = a.ParentAssetId
    OUTER APPLY (
        SELECT TOP (1) ai.Id AS IntakeId, ai.Number AS IntakeNumber, t.Code AS IntakeTransactionCode, ai.DocumentDate AS IntakeDocumentDate,
               l.LineNumber AS IntakeLineNumber, ai.SourceDocumentRef, l.SourceDocumentType
        FROM fa.AssetIntakeLine AS l
        JOIN fa.AssetIntake AS ai ON ai.Id = l.AssetIntakeId
        JOIN core.TransactionType AS t ON t.Id = ai.TransactionTypeId
        WHERE l.AssetId = a.Id
        ORDER BY ai.Id) AS src
    WHERE a.Id = @Id AND a.CompanyId = @CompanyId;

    IF @@ROWCOUNT = 0
        RETURN;

    SELECT p.ValidFrom, p.ValidTo, p.LocationId, l.Code AS LocationCode, l.Name AS LocationName, p.ResponsibleEmployeeId,
           CASE WHEN e.Id IS NOT NULL THEN CONCAT(e.FirstName, N' ', e.LastName) END AS ResponsibleName, p.CostCenterId, cc.Code AS CostCenterCode,
           cc.Name AS CostCenterName, p.DepartmentId, d.Name AS DepartmentName, p.SourceDocumentType, p.SourceDocumentId,
           CASE p.SourceDocumentType WHEN 'FixedAssets.AssetIntake' THEN ai.Number END AS SourceNumber
    FROM fa.AssetPlacement AS p
    LEFT JOIN core.Location AS l ON l.Id = p.LocationId
    LEFT JOIN core.Employee AS e ON e.Id = p.ResponsibleEmployeeId
    LEFT JOIN core.DimensionValue AS cc ON cc.Id = p.CostCenterId
    LEFT JOIN core.DimensionValue AS d ON d.Id = p.DepartmentId
    LEFT JOIN fa.AssetIntake AS ai ON p.SourceDocumentType = 'FixedAssets.AssetIntake' AND ai.Id = p.SourceDocumentId
    WHERE p.AssetId = @Id
    ORDER BY p.ValidFrom DESC, p.Id DESC;

    SELECT b.BookCode, b.DepreciationProfileId, pr.Code AS ProfileCode, pr.Name AS ProfileName, pr.Method, b.UsefulLifeMonths,
           b.PriorDepreciationMonths, b.DepreciationStart, b.DepreciationEnd, b.SalvageValue, b.IsSuspended,
           ISNULL(v.IntakeValue, 0) AS IntakeValue, ISNULL(v.ImprovementValue, 0) AS ImprovementValue, ISNULL(v.GrossValue, 0) AS GrossValue,
           ISNULL(v.AccumulatedDepreciation, 0) AS AccumulatedDepreciation, ISNULL(v.Impairment, 0) AS Impairment,
           ISNULL(v.RevaluationReserve, 0) AS RevaluationReserve, ISNULL(v.DepreciatedMonths, 0) AS DepreciatedMonths
    FROM fa.AssetBook AS b
    JOIN fa.AssetBookType AS bt ON bt.Code = b.BookCode
    JOIN fa.DepreciationProfile AS pr ON pr.Id = b.DepreciationProfileId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
    WHERE b.AssetId = @Id
    ORDER BY bt.SortOrder;

    SELECT a.Id, a.InventoryNumber, a.Name, a.Status, a.ComponentNo, ISNULL(v.GrossValue, 0) AS BookGross
    FROM fa.Asset AS a
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = a.Id AND v.BookCode = 'BOOK'
    WHERE a.ParentAssetId = @Id AND a.CompanyId = @CompanyId AND a.Status <> 0
    ORDER BY a.ComponentNo;

    -- Istoricul (M4.9): documentele cu efect in jurnal, pe regim, plus bonurile de miscare fara efect valoric si conservarile (validate sau stornate),
    -- cu numarul, tranzactia si data documentului de orice fel; in ordinea datei, apoi a jurnalului.
    WITH Ledger AS (
        SELECT g.DocumentType, g.DocumentId, g.MovementType, g.PeriodDate,
               SUM(CASE WHEN g.BookCode = 'BOOK' THEN g.GrossDelta ELSE 0 END) AS BookGrossDelta,
               SUM(CASE WHEN g.BookCode = 'BOOK' THEN g.DepreciationDelta ELSE 0 END) AS BookDepreciationDelta,
               SUM(CASE WHEN g.BookCode = 'TAX' THEN g.GrossDelta ELSE 0 END) AS TaxGrossDelta,
               SUM(CASE WHEN g.BookCode = 'TAX' THEN g.DepreciationDelta ELSE 0 END) AS TaxDepreciationDelta,
               MIN(g.Id) AS FirstId
        FROM fa.AssetLedger AS g
        WHERE g.AssetId = @Id
        GROUP BY g.DocumentType, g.DocumentId, g.MovementType, g.PeriodDate
    ), Events AS (
        SELECT DocumentType, DocumentId, MovementType, PeriodDate, BookGrossDelta, BookDepreciationDelta, TaxGrossDelta, TaxDepreciationDelta, FirstId
        FROM Ledger
        UNION ALL
        SELECT 'FixedAssets.AssetTransfer', t.Id, 'TRANSFER', t.DocumentDate, 0, 0, 0, 0, CAST(0 AS bigint)
        FROM fa.AssetTransferLine AS l
        JOIN fa.AssetTransfer AS t ON t.Id = l.AssetTransferId
        WHERE l.AssetId = @Id AND t.Status IN (3, 8)
          AND NOT EXISTS (SELECT 1 FROM Ledger AS x WHERE x.DocumentType = 'FixedAssets.AssetTransfer' AND x.DocumentId = t.Id)
        UNION ALL
        SELECT 'FixedAssets.AssetConservation', c.Id, CASE c.ConservationKind WHEN 'START' THEN 'CONSERVATION_START' ELSE 'CONSERVATION_END' END,
               c.EffectiveMonth, 0, 0, 0, 0, CAST(0 AS bigint)
        FROM fa.AssetConservationLine AS l
        JOIN fa.AssetConservation AS c ON c.Id = l.AssetConservationId
        WHERE l.AssetId = @Id AND c.Status IN (3, 8)
    )
    SELECT e.DocumentType, e.DocumentId, d.Number, d.TransactionCode, d.DocumentDate, e.MovementType, e.PeriodDate, e.BookGrossDelta,
           e.BookDepreciationDelta, e.TaxGrossDelta, e.TaxDepreciationDelta, e.FirstId
    FROM Events AS e
    OUTER APPLY (
        SELECT x.Number, tt.Code AS TransactionCode, x.DocumentDate FROM fa.AssetIntake AS x JOIN core.TransactionType AS tt ON tt.Id = x.TransactionTypeId
        WHERE e.DocumentType = 'FixedAssets.AssetIntake' AND x.Id = e.DocumentId
        UNION ALL
        SELECT x.Number, tt.Code, x.DocumentDate FROM fa.AssetTransfer AS x JOIN core.TransactionType AS tt ON tt.Id = x.TransactionTypeId
        WHERE e.DocumentType = 'FixedAssets.AssetTransfer' AND x.Id = e.DocumentId
        UNION ALL
        SELECT x.Number, tt.Code, x.DocumentDate FROM fa.AssetValueChange AS x JOIN core.TransactionType AS tt ON tt.Id = x.TransactionTypeId
        WHERE e.DocumentType = 'FixedAssets.AssetValueChange' AND x.Id = e.DocumentId
        UNION ALL
        SELECT x.Number, tt.Code, x.DocumentDate FROM fa.AssetConservation AS x JOIN core.TransactionType AS tt ON tt.Id = x.TransactionTypeId
        WHERE e.DocumentType = 'FixedAssets.AssetConservation' AND x.Id = e.DocumentId
        UNION ALL
        SELECT x.Number, tt.Code, x.DocumentDate FROM fa.AssetRestructure AS x JOIN core.TransactionType AS tt ON tt.Id = x.TransactionTypeId
        WHERE e.DocumentType = 'FixedAssets.AssetRestructure' AND x.Id = e.DocumentId
        UNION ALL
        SELECT x.Number, tt.Code, x.DocumentDate FROM fa.AssetDisposal AS x JOIN core.TransactionType AS tt ON tt.Id = x.TransactionTypeId
        WHERE e.DocumentType = 'FixedAssets.AssetDisposal' AND x.Id = e.DocumentId
    ) AS d
    ORDER BY COALESCE(d.DocumentDate, e.PeriodDate), CASE WHEN e.FirstId = 0 THEN 1 ELSE 0 END, e.FirstId;

    SELECT c.Id, c.Number, t.Code AS TransactionCode, c.CommissioningDate, c.Status, c.IsAutomatic, c.ReversalDate
    FROM fa.AssetCommissioningLine AS l
    JOIN fa.AssetCommissioning AS c ON c.Id = l.AssetCommissioningId
    JOIN core.TransactionType AS t ON t.Id = c.TransactionTypeId
    WHERE l.AssetId = @Id AND c.Status IN (2, 3)
    ORDER BY c.CommissioningDate, c.Id;
END;
