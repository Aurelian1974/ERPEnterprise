-- Tranzactiile livrate ale Mijloacelor fixe (02.15 M1 3.2): cele 44 si MFI-ADJ (M2.4b), ca tranzactii de sistem pentru toate firmele (CompanyId NULL, IsSystem = 1), cu sursele lor.
-- Comportamentul e definit in cod (Erp.FixedAssets.Application.Behaviors.FixedAssetBehaviors); un test verifica ca seed-ul si codul coincid.
-- MERGE (MIG-06): la rulari repetate se reiau doar campurile fixate de comportament; denumirea, ordinea si activitatea raman ale clientului.
-- Toleranta e 0 pe toate (bunurile se iau pe bucata sau pe valoare exacta). Drepturile pe roluri raman goale (tranzactia e a tuturor, Nucleu 3.6.1).
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Types TABLE (Code nvarchar(20) NOT NULL, Name nvarchar(150) NOT NULL, DocumentType varchar(40) NOT NULL, Behavior varchar(60) NOT NULL,
    Mode tinyint NOT NULL, ConsumptionGroup varchar(20) NULL, AllowManualLines bit NOT NULL, AllowCostCenter bit NOT NULL, SortOrder int NOT NULL);

INSERT INTO @Types (Code, Name, DocumentType, Behavior, Mode, ConsumptionGroup, AllowManualLines, AllowCostCenter, SortOrder) VALUES
    (N'MFI-FF', N'Intrare din factura de furnizor', 'FixedAssets.AssetIntake', 'Intake.FromSupplierInvoice', 2, 'ASSET_IN', 0, 0, 10),
    (N'MFI-NIR', N'Intrare din NIR (bunuri recepționate înaintea facturii)', 'FixedAssets.AssetIntake', 'Intake.FromReceipt', 2, 'ASSET_IN', 0, 0, 20),
    (N'MFI-INC', N'Decontarea investiției în curs', 'FixedAssets.AssetIntake', 'Intake.FromConstruction', 2, 'SETTLE_CIP', 0, 0, 30),
    (N'MFI-PRD', N'Intrare din producție proprie', 'FixedAssets.AssetIntake', 'Intake.OwnProduction', 1, NULL, 1, 1, 40),
    (N'MFI-APT', N'Intrare prin aport la capital', 'FixedAssets.AssetIntake', 'Intake.Contribution', 1, NULL, 1, 1, 50),
    (N'MFI-DON', N'Intrare cu titlu gratuit (donație, sponsorizare primită)', 'FixedAssets.AssetIntake', 'Intake.Donation', 1, NULL, 1, 1, 60),
    (N'MFI-LSG', N'Intrare în leasing financiar', 'FixedAssets.AssetIntake', 'Intake.FinanceLease', 1, NULL, 1, 1, 70),
    (N'MFI-PLS', N'Plus la inventar', 'FixedAssets.AssetIntake', 'Intake.CountSurplus', 2, 'COUNT_DIFF', 0, 0, 80),
    (N'MFI-GRP', N'Intrare prin transfer din altă firmă a grupului', 'FixedAssets.AssetIntake', 'Intake.IntraGroup', 2, 'GROUP_TRANSFER', 0, 0, 90),
    (N'MFI-INI', N'Preluare inițială (implementare), cu amortizarea deja calculată', 'FixedAssets.AssetIntake', 'Intake.OpeningBalance', 1, NULL, 1, 1, 100),
    (N'MFI-ADJ', N'Ajustarea valorii de intrare (diferență de preț NIR → factură)', 'FixedAssets.AssetIntake', 'Intake.PriceAdjustment', 1, NULL, 0, 0, 110),
    (N'INC-MAN', N'Investiție în curs', 'FixedAssets.ConstructionInProgress', 'Construction.Manual', 1, NULL, 1, 1, 10),
    (N'INC-FF', N'Adăugare factură la investiția în curs', 'FixedAssets.ConstructionCost', 'Construction.AddInvoice', 2, 'CIP_IN', 0, 0, 20),
    (N'INC-BC', N'Adăugare consum din stoc la investiția în curs', 'FixedAssets.ConstructionCost', 'Construction.AddStockIssue', 2, 'CIP_IN', 0, 0, 30),
    (N'PIF-MFI', N'Punere în funcțiune din intrare', 'FixedAssets.AssetCommissioning', 'Commissioning.FromIntake', 2, 'COMMISSION', 0, 0, 10),
    (N'AML-LUN', N'Amortizarea lunii', 'FixedAssets.DepreciationRun', 'Depreciation.Monthly', 1, NULL, 0, 0, 10),
    (N'BMF-MAN', N'Bon de mișcare', 'FixedAssets.AssetTransfer', 'Transfer.Manual', 1, NULL, 1, 1, 10),
    (N'MVM-MOD', N'Modernizare din factură', 'FixedAssets.AssetValueChange', 'ValueChange.ImprovementFromInvoice', 2, 'ASSET_IN', 0, 0, 10),
    (N'MVM-MODM', N'Modernizare manuală (din producție proprie sau din investiție)', 'FixedAssets.AssetValueChange', 'ValueChange.Improvement', 2, 'SETTLE_CIP', 1, 0, 20),
    (N'MVM-DEP', N'Depreciere (ajustare pentru depreciere)', 'FixedAssets.AssetValueChange', 'ValueChange.Impairment', 1, NULL, 1, 0, 30),
    (N'MVM-DEPR', N'Reluarea deprecierii', 'FixedAssets.AssetValueChange', 'ValueChange.ImpairmentReversal', 2, 'IMPAIRMENT', 0, 0, 40),
    (N'MVM-REV', N'Reevaluare ocazională', 'FixedAssets.AssetValueChange', 'ValueChange.Revaluation', 1, NULL, 1, 0, 50),
    (N'MVM-REVM', N'Reevaluare în masă (pe filtre)', 'FixedAssets.AssetValueChange', 'ValueChange.MassRevaluation', 1, NULL, 1, 0, 60),
    (N'MVM-DNU', N'Schimbarea duratei de amortizare', 'FixedAssets.AssetValueChange', 'ValueChange.UsefulLife', 1, NULL, 1, 0, 70),
    (N'MVM-RCL', N'Reclasificare în altă grupă', 'FixedAssets.AssetValueChange', 'ValueChange.Reclassification', 1, NULL, 1, 0, 80),
    (N'CNS-PUN', N'Punere în conservare', 'FixedAssets.AssetConservation', 'Conservation.Start', 1, NULL, 1, 0, 10),
    (N'CNS-REP', N'Repunere în funcțiune', 'FixedAssets.AssetConservation', 'Conservation.End', 2, 'CONSERVATION', 0, 0, 20),
    (N'CDM-CMP', N'Compunere', 'FixedAssets.AssetRestructure', 'Restructure.Merge', 1, NULL, 1, 0, 10),
    (N'CDM-DSC', N'Descompunere', 'FixedAssets.AssetRestructure', 'Restructure.Split', 1, NULL, 1, 0, 20),
    (N'IMF-VZ', N'Ieșire prin vânzare', 'FixedAssets.AssetDisposal', 'Disposal.Sale', 2, 'DISPOSE', 0, 0, 10),
    (N'IMF-CAS', N'Casare (scoatere din funcțiune)', 'FixedAssets.AssetDisposal', 'Disposal.Scrap', 1, NULL, 1, 0, 20),
    (N'IMF-LIP', N'Lipsă la inventar', 'FixedAssets.AssetDisposal', 'Disposal.CountShortage', 2, 'COUNT_DIFF', 0, 0, 30),
    (N'IMF-DON', N'Ieșire prin donație sau sponsorizare', 'FixedAssets.AssetDisposal', 'Disposal.Donation', 1, NULL, 1, 0, 40),
    (N'IMF-APT', N'Ieșire prin aport la capitalul altei societăți', 'FixedAssets.AssetDisposal', 'Disposal.Contribution', 1, NULL, 1, 0, 50),
    (N'IMF-GRP', N'Transfer în altă firmă a grupului', 'FixedAssets.AssetDisposal', 'Disposal.IntraGroup', 2, 'DISPOSE', 0, 0, 60),
    (N'IMF-OB', N'Trecere în obiecte de inventar', 'FixedAssets.AssetDisposal', 'Disposal.ToInventoryObject', 1, NULL, 1, 0, 70),
    (N'OBF-BC', N'Dare în folosință din bonul de consum', 'FixedAssets.InUseIssue', 'InUse.FromStockIssue', 2, 'IN_USE', 0, 0, 10),
    (N'OBF-INI', N'Preluare inițială în folosință', 'FixedAssets.InUseIssue', 'InUse.OpeningBalance', 1, NULL, 1, 0, 20),
    (N'OBF-MF', N'Dare în folosință din mijloc fix', 'FixedAssets.InUseIssue', 'InUse.FromAsset', 2, 'IN_USE', 0, 0, 30),
    (N'OBT-MAN', N'Transfer între persoane sau locații', 'FixedAssets.InUseTransfer', 'InUse.Transfer', 1, NULL, 1, 0, 10),
    (N'OBR-MAN', N'Restituire în magazie', 'FixedAssets.InUseReturn', 'InUse.Return', 1, NULL, 1, 0, 10),
    (N'OBC-MAN', N'Casare de obiecte de inventar', 'FixedAssets.InUseWriteOff', 'InUse.WriteOff', 1, NULL, 1, 0, 10),
    (N'OBC-LIP', N'Lipsă de obiecte de inventar (imputată sau neimputabilă)', 'FixedAssets.InUseWriteOff', 'InUse.Shortage', 2, 'COUNT_DIFF', 0, 0, 20),
    (N'INV-ANUAL', N'Inventarierea anuală', 'FixedAssets.AssetCount', 'Count.Standard', 1, NULL, 1, 0, 10),
    (N'INV-PARTIAL', N'Inventariere parțială în cursul anului', 'FixedAssets.AssetCount', 'Count.Standard', 1, NULL, 1, 0, 20),
    (N'INV-PREDARE', N'Inventariere la schimbarea responsabilului de loc', 'FixedAssets.AssetCount', 'Count.Handover', 1, NULL, 1, 0, 30);

MERGE core.TransactionType AS target
USING @Types AS source
ON target.CompanyId IS NULL AND target.DocumentType = source.DocumentType AND target.CodeKey = UPPER(source.Code)
WHEN MATCHED AND target.IsSystem = 1 AND (target.Module <> 'fa' OR target.Behavior <> source.Behavior OR target.Mode <> source.Mode
        OR target.ConsumptionGroup IS DISTINCT FROM source.ConsumptionGroup OR target.LimitsConsumption <> 1
        OR target.AllowManualLines <> source.AllowManualLines OR target.AllowCostCenter <> source.AllowCostCenter) THEN
    UPDATE SET Module = 'fa', Behavior = source.Behavior, Mode = source.Mode, ConsumptionGroup = source.ConsumptionGroup, LimitsConsumption = 1,
        AllowManualLines = source.AllowManualLines, AllowCostCenter = source.AllowCostCenter, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (CompanyId, Module, DocumentType, Behavior, Code, Name, Mode, ConsumptionGroup, OverTolerancePct, LimitsConsumption, AllowManualLines,
        AllowCostCenter, IsSystem, IsActive, SortOrder, CreatedBy)
    VALUES (NULL, 'fa', source.DocumentType, source.Behavior, source.Code, source.Name, source.Mode, source.ConsumptionGroup, 0, 1,
        source.AllowManualLines, source.AllowCostCenter, 1, 1, source.SortOrder, 1);

-- Sursele: TypeCode e codul tranzactiei livrate; Level 1 pe linie / 2 pe antet; Measure 1 cantitate / 2 valoare.
DECLARE @Sources TABLE (TypeCode nvarchar(20) NOT NULL, SourceDocumentType varchar(40) NOT NULL, IsPrimary bit NOT NULL, [Level] tinyint NOT NULL,
    Measure tinyint NOT NULL, AllowedStatuses nvarchar(100) NULL);

INSERT INTO @Sources (TypeCode, SourceDocumentType, IsPrimary, [Level], Measure, AllowedStatuses) VALUES
    (N'MFI-FF', 'Purchasing.SupplierInvoice', 1, 1, 1, N'[3]'),
    (N'MFI-NIR', 'Purchasing.GoodsReceipt', 1, 1, 1, N'[3]'),
    (N'MFI-INC', 'FixedAssets.ConstructionInProgress', 1, 2, 2, N'[1,2]'),
    (N'MFI-PLS', 'FixedAssets.AssetCount', 1, 1, 1, N'[3]'),
    (N'MFI-GRP', 'FixedAssets.AssetDisposal', 1, 1, 1, N'[3]'),
    (N'INC-FF', 'Purchasing.SupplierInvoice', 1, 1, 1, N'[3]'),
    (N'INC-BC', 'Inventory.Consumption', 1, 1, 1, N'[2]'),
    (N'PIF-MFI', 'FixedAssets.AssetIntake', 1, 1, 1, N'[2]'),
    (N'PIF-MFI', 'FixedAssets.AssetRestructure', 0, 1, 1, N'[3]'),
    (N'MVM-MOD', 'Purchasing.SupplierInvoice', 1, 1, 1, N'[3]'),
    (N'MVM-MODM', 'FixedAssets.ConstructionInProgress', 0, 2, 2, N'[1,2]'),
    (N'MVM-DEPR', 'FixedAssets.AssetValueChange', 1, 1, 1, N'[3]'),
    (N'CNS-REP', 'FixedAssets.AssetConservation', 1, 1, 1, N'[3]'),
    (N'IMF-VZ', 'Sales.Invoice', 1, 1, 1, N'[3,4]'),
    (N'IMF-GRP', 'Sales.Invoice', 1, 1, 1, N'[3,4]'),
    (N'IMF-LIP', 'FixedAssets.AssetCount', 1, 1, 1, N'[3]'),
    (N'OBF-BC', 'Inventory.Consumption', 1, 1, 1, N'[2]'),
    (N'OBF-MF', 'FixedAssets.AssetDisposal', 1, 1, 1, N'[3]'),
    (N'OBC-LIP', 'FixedAssets.AssetCount', 1, 1, 1, N'[3]');

MERGE core.TransactionTypeSource AS target
USING (
    SELECT t.Id AS TransactionTypeId, s.SourceDocumentType, s.IsPrimary, s.[Level], s.Measure, s.AllowedStatuses
    FROM @Sources AS s
    JOIN @Types AS d ON d.Code = s.TypeCode
    JOIN core.TransactionType AS t ON t.CompanyId IS NULL AND t.DocumentType = d.DocumentType AND t.CodeKey = UPPER(d.Code) AND t.IsSystem = 1
) AS source
ON target.TransactionTypeId = source.TransactionTypeId AND target.SourceDocumentType = source.SourceDocumentType
WHEN MATCHED AND (target.IsPrimary <> source.IsPrimary OR target.[Level] <> source.[Level] OR target.Measure <> source.Measure
        OR target.AllowedStatuses IS DISTINCT FROM source.AllowedStatuses) THEN
    UPDATE SET IsPrimary = source.IsPrimary, [Level] = source.[Level], Measure = source.Measure, AllowedStatuses = source.AllowedStatuses
WHEN NOT MATCHED BY TARGET THEN
    INSERT (TransactionTypeId, SourceDocumentType, IsPrimary, [Level], Measure, AllowedStatuses, FilterCode, IsRequired)
    VALUES (source.TransactionTypeId, source.SourceDocumentType, source.IsPrimary, source.[Level], source.Measure, source.AllowedStatuses, NULL, 0);
