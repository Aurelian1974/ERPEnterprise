-- Modelele de contare ale intrarilor de mijloace fixe (02.15 M2 3.4 pasul 4, 5.1; 02.02 C2 3.2; MIG-06). Mijloacele fixe trimit componenta
-- AssetCost pe fiecare fisa, cu grupa (contul de imobilizare din grupa, cheia FixedAsset) si operatia intrarii ca OperationTypeCode; contrapartida
-- se alege pe operatie. Stornarea (MijlocFixAnulat) are aceleasi linii; sumele vin cu semn opus (storno in rosu).
-- Modelul se creeaza daca tipul lui de eveniment nu are model; liniile livrate lipsa se adauga si pe un model de sistem existent, ca partile
-- urmatoare (M2.4 achizitia pe 231.PRL, M2.5 investitia pe 231) sa-si aduca liniile. Clientul isi poate schimba modelul din ecran.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Chart int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

DECLARE @Models TABLE (EventType varchar(80), Name nvarchar(200));
INSERT INTO @Models VALUES
    ('MijlocFixIntrat', N'Intrare de mijloc fix'),
    ('MijlocFixAnulat', N'Stornarea intrării de mijloc fix');

DECLARE @Lines TABLE (EventType varchar(80), LineNumber int, Component varchar(40), FilterType nvarchar(30), Side tinyint, AccountKey varchar(40),
    DefaultCode nvarchar(20), CopyDimensions tinyint);
INSERT INTO @Lines
SELECT m.EventType, v.LineNumber, v.Component, v.FilterType, v.Side, v.AccountKey, v.DefaultCode, v.CopyDimensions
FROM @Models AS m
CROSS JOIN (VALUES
    -- Debit: contul de imobilizare al grupei (21x, 20x).
    (1,  'AssetCost', NULL,             1, 'FixedAsset',               NULL,    0),
    -- Credit, dupa modul de obtinere: productie proprie 722, aport 456, donatie 4753, leasing financiar 167.
    (10, 'AssetCost', N'OWN_PRODUCTION', 2, 'OwnProductionAssetIncome', N'722',  4),
    (11, 'AssetCost', N'CONTRIBUTION',   2, 'ContributionInKind',       N'456',  0),
    (12, 'AssetCost', N'DONATION',       2, 'DonationReceived',         N'4753', 0),
    (13, 'AssetCost', N'FINANCE_LEASE',  2, 'LeaseLiability',           N'167',  0),
    -- Plusul la inventar (MFI-PLS, pasul M7.8): 4754 „Plusuri de inventar de natura imobilizărilor” (OMFP 1802 pct. 394 alin. (3)).
    (16, 'AssetCost', N'COUNT_SURPLUS',  2, 'InventorySurplusReceived', N'4754', 0),
    -- Intrarea din factura de furnizor (MFI-FF, M2.4): valoarea trece de pe 231.PRL, unde a pus-o factura, pe contul grupei.
    (14, 'AssetCost', N'SUPPLIER_INVOICE', 2, 'AssetPendingIntake',     N'231.PRL', 0),
    -- Decontarea investiției în curs (MFI-INC, M2.5): AssetCost are operația CONSTRUCTION (doar debitul 21x); creditul e componenta ConstructionCost, cu grupa
    -- investiției (contul ei, 231.INV sau 235) și proiectul.
    (15, 'ConstructionCost', NULL,       2, 'ConstructionInProgress',   N'231.INV', 8)
) AS v (LineNumber, Component, FilterType, Side, AccountKey, DefaultCode, CopyDimensions);

INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT m.EventType, m.Name, j.Id, 1, 1
FROM @Models AS m
JOIN fin.Journal AS j ON j.CompanyId IS NULL AND j.CodeKey = N'MF'
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = m.EventType);

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM @Models AS m
JOIN fin.PostingModel AS pm ON pm.EventType = m.EventType AND pm.IsSystem = 1
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions,
    DescriptionTemplate)
SELECT pv.Id, l.LineNumber, l.Component, l.FilterType, l.Side, l.AccountKey, a.Id, l.CopyDimensions, N'{DocumentNumber}'
FROM @Lines AS l
JOIN fin.PostingModel AS pm ON pm.EventType = l.EventType AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = l.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS x WHERE x.VariantId = pv.Id AND x.LineNumber = l.LineNumber);

-- Factura de furnizor cu linii de imobilizare (A5; 02.15 M2 3.3, pasul M2.4): în locul cheltuielii (Net), „AssetPending” = valoarea liniei de mijloc fix, cu TVA-ul
-- nedeductibil, pe 231.PRL (de preluat în registru), și „CipPending” = linia de investiție în curs pe 231.INV, cu proiectul. Se adaugă variantelor livrate ale modelului
-- FacturaFurnizorValidata, doar dacă lipsesc, după ultima linie. Datoria rămâne pe 401 (componenta Total, cheia PartnerPayable): precizarea M2.4 față de 404.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id) + x.LineOrder, x.Component, NULL, 1, x.AccountKey, a.Id,
       x.CopyDimensions, N'{DocumentNumber}'
FROM (VALUES (1, 'AssetPending', 'AssetPendingIntake', N'231.PRL', 0), (2, 'CipPending', 'ConstructionInProgress', N'231.INV', 8))
    AS x (LineOrder, Component, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = 'FacturaFurnizorValidata' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority IN (10, 20, 90)
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.Component = x.Component);

-- „Nu e imobilizare” (M2 3.3; ImobilizareReincadrata, Achiziții): linia de imobilizare a facturii trece pe cheltuială, „6xx = 231.PRL” (Net = cheltuiala după
-- articol, cu centrul de cost și proiectul, ca la factură; AssetPending = 231.PRL). Jurnalul facturilor de furnizor.
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT 'ImobilizareReincadrata', N'Linie de imobilizare reîncadrată pe cheltuială', pm.JournalId, 1, 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'FacturaFurnizorValidata' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'ImobilizareReincadrata');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'ImobilizareReincadrata' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, NULL, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber} reîncadrare'
FROM (VALUES (1, 'Net', 1, 'Expense', N'628', 60), (2, 'AssetPending', 2, 'AssetPendingIntake', N'231.PRL', 0),
             -- Linia de investiție în curs refuzată (M2.5): „6xx = 231.INV”, cu proiectul liniei.
             (3, 'CipPending', 2, 'ConstructionInProgress', N'231.INV', 8))
    AS x (LineNumber, Component, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = 'ImobilizareReincadrata' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);
-- Mijlocul fix receptionat inaintea facturii (A4; 02.15 M2.4b, NonStockAssetKind = 1 pe linia NIR-ului): in locul cheltuielii, „AssetPending” = netul liniei pe 231.PRL
-- („231.PRL = 408”), de preluat in registru (MFI-NIR); stornarea NIR-ului trimite aceeasi componenta cu minus. Se adauga variantei standard, doar daca lipseste.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id) + x.Offset, 'AssetPending', NULL, x.Side, x.AccountKey, a.Id,
       0, N'{DocumentNumber}'
FROM (VALUES (1, 1, 'AssetPendingIntake', N'231.PRL'), (2, 2, 'GoodsReceivedNotInvoiced', N'408')) AS x (Offset, Side, AccountKey, DefaultCode)
JOIN fin.PostingModel AS pm ON pm.EventType IN ('ReceptieNIRValidata', 'ReceptieNIRStornata')
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.Component = 'AssetPending');

-- Costurile investiției în curs (02.15 M2 3.5, pasul M2.5a; InvestitieCostAdaugat / InvestitieCostStornat): manopera și regia proprie „231.INV = 722” (componenta
-- ConstructionCost, cu grupa investiției și proiectul pe debit, centrul de cost pe 722); stornarea are aceleași linii, cu sumele de semn opus. Factura (INC-FF) e contată
-- de Achiziții pe 231.INV, deci adăugarea ei nu are bloc contabil. Jurnalul MF.
DECLARE @CipModels TABLE (EventType varchar(80), Name nvarchar(200));
INSERT INTO @CipModels VALUES
    ('InvestitieCostAdaugat', N'Cost adăugat la investiția în curs'),
    ('InvestitieCostStornat', N'Stornarea unui cost al investiției în curs');

INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT m.EventType, m.Name, j.Id, 1, 1
FROM @CipModels AS m
JOIN fin.Journal AS j ON j.CompanyId IS NULL AND j.CodeKey = N'MF'
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = m.EventType);

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM @CipModels AS m
JOIN fin.PostingModel AS pm ON pm.EventType = m.EventType AND pm.IsSystem = 1
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, 'ConstructionCost', NULL, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber}'
FROM @CipModels AS m
CROSS JOIN (VALUES (1, 1, 'ConstructionInProgress', N'231.INV', 8), (2, 2, 'OwnProductionAssetIncome', N'722', 4))
    AS x (LineNumber, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = m.EventType AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Bonul de consum pe investitia in curs (02.05 S2 3.7; 02.15 M2 3.5, pasul M2.5b): linia de pe proiectul unei investitii deschise trimite „CipPending” in locul
-- contrapartidei de cheltuiala (CounterOut), deci „231.INV = 3xx”, cu proiectul; stornarea bonului, cu minus. Se adauga variantei standard a miscarilor de stoc,
-- doar daca lipseste, dupa ultima linie.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id) + 1, 'CipPending', NULL, 1, 'ConstructionInProgress', a.Id,
       8, N'{DocumentNumber}'
FROM fin.PostingModel AS pm
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = N'231.INV'
WHERE pm.EventType = 'MiscareStocValidata' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.Component = 'CipPending');

-- Amortizarea lunara a mijloacelor fixe (02.15 M3 3.2, 4.1, pasul M3.5; C2: AmortizareCalculata / AmortizareStornata): „6811 = 28xx” pe componenta Depreciation,
-- cu grupa (contul de amortizare al grupei, cheia AccumulatedDepreciation) si centrul de cost pe cheltuiala; stornarea are aceleasi linii, cu sumele de semn
-- opus. Transferul surplusului din reevaluare (pasul M4.4): componenta SurplusTransfer, „105 = 1175”. Reluarea la venituri a donatiilor si a plusurilor
-- la inventar (pasul M7.8): componenta GrantRelease, „4753 = 7584” (DONATION) sau „4754 = 7584” (COUNT_SURPLUS). Jurnalul MF.
DECLARE @DepreciationModels TABLE (EventType varchar(80), Name nvarchar(200));
INSERT INTO @DepreciationModels VALUES
    ('AmortizareCalculata', N'Amortizarea lunară a mijloacelor fixe'),
    ('AmortizareStornata', N'Stornarea amortizării lunare a mijloacelor fixe');

INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT m.EventType, m.Name, j.Id, 1, 1
FROM @DepreciationModels AS m
JOIN fin.Journal AS j ON j.CompanyId IS NULL AND j.CodeKey = N'MF'
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = m.EventType);

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM @DepreciationModels AS m
JOIN fin.PostingModel AS pm ON pm.EventType = m.EventType AND pm.IsSystem = 1
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, x.FilterType, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber}'
FROM @DepreciationModels AS m
CROSS JOIN (VALUES (1, 'Depreciation', NULL, 1, 'DepreciationExpense', N'6811', 4), (2, 'Depreciation', NULL, 2, 'AccumulatedDepreciation', NULL, 0),
                   (3, 'SurplusTransfer', NULL, 1, 'RevaluationReserve', N'105', 0), (4, 'SurplusTransfer', NULL, 2, 'RealizedRevaluationSurplus', N'1175', 0),
                   (5, 'GrantRelease', N'DONATION', 1, 'DonationReceived', N'4753', 0),
                   (6, 'GrantRelease', N'COUNT_SURPLUS', 1, 'InventorySurplusReceived', N'4754', 0),
                   (7, 'GrantRelease', NULL, 2, 'InvestmentSubsidyIncome', N'7584', 4),
                   -- Subventiile trecute pe fisa (02.15 M7.8, raspunsul 14): „4751/4752/4758 = 7584”.
                   (8, 'GrantRelease', N'SUBSIDY_4751', 1, 'GovernmentSubsidy', N'4751', 0),
                   (9, 'GrantRelease', N'SUBSIDY_4752', 1, 'SubsidyLoan', N'4752', 0),
                   (10, 'GrantRelease', N'SUBSIDY_4758', 1, 'OtherSubsidy', N'4758', 0))
    AS x (LineNumber, Component, FilterType, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = m.EventType AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Operatiile de valoare ale mijloacelor fixe (02.15 M4 3.2, 5; C2: MijlocFixModificat, validarea si stornarea cu sumele de semn opus). Pasul M4.2, modernizarea:
-- AssetCost pe contul grupei (21x, debit), contrapartida dupa operatie: din factura „= 231.PRL” (IMPROVEMENT_INVOICE), din productia proprie „= 722”
-- (IMPROVEMENT_OWN, cu centrul de cost); din investitia in curs (IMPROVEMENT_CIP) creditul e componenta ConstructionCost „= 231.INV”, cu proiectul.
-- Pasii M4.3-M4.6 adauga liniile deprecierii, reevaluarii si reclasificarii, doar daca lipsesc. Jurnalul MF.
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT 'MijlocFixModificat', N'Modificarea valorii mijloacelor fixe', j.Id, 1, 1
FROM fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'MF' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'MijlocFixModificat');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'MijlocFixModificat' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, x.FilterType, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber}'
FROM (VALUES
        (1, 'AssetCost', NULL,                    1, 'FixedAsset',               NULL,      0),
        (2, 'AssetCost', N'IMPROVEMENT_INVOICE',  2, 'AssetPendingIntake',       N'231.PRL', 0),
        (3, 'AssetCost', N'IMPROVEMENT_OWN',      2, 'OwnProductionAssetIncome', N'722',     4),
        (4, 'ConstructionCost', NULL,             2, 'ConstructionInProgress',   N'231.INV', 8),
        -- Deprecierea si reluarea ei (pasul M4.3): AssetImpairment cu operatia felului de document; „6813 = 29xx” si „29xx = 7813”, cu centrul de cost.
        (5, 'AssetImpairment', N'IMPAIRMENT',          1, 'ImpairmentExpense',        N'6813',    4),
        (6, 'AssetImpairment', N'IMPAIRMENT',          2, 'ImpairmentAllowance',      NULL,       0),
        (7, 'AssetImpairment', N'IMPAIRMENT_REVERSAL', 1, 'ImpairmentAllowance',      NULL,       0),
        (8, 'AssetImpairment', N'IMPAIRMENT_REVERSAL', 2, 'ImpairmentReversalIncome', N'7813',    4),
        -- Reevaluarea (pasul M4.4): AssetRevaluation, cate o pereche pe operatie. Amortizarea eliminata (metoda neta) sau scazuta „28xx = 21x”, crescuta
        -- (metoda bruta) „21x = 28xx”; deprecierea inchisa „29xx = 21x”; diferenta pe rezerva „21x = 105” / „105 = 21x”, pe venit „21x = 7813” (pana la
        -- cheltuiala anterioara), pe cheltuiala „6813 = 21x” (dupa rezerva), cu centrul de cost.
        (9,  'AssetRevaluation', N'REV_DEP_OFF',      1, 'AccumulatedDepreciation',  NULL,   0),
        (10, 'AssetRevaluation', N'REV_DEP_OFF',      2, 'FixedAsset',               NULL,   0),
        (11, 'AssetRevaluation', N'REV_DEP_ON',       1, 'FixedAsset',               NULL,   0),
        (12, 'AssetRevaluation', N'REV_DEP_ON',       2, 'AccumulatedDepreciation',  NULL,   0),
        (13, 'AssetRevaluation', N'REV_IMP_OFF',      1, 'ImpairmentAllowance',      NULL,   0),
        (14, 'AssetRevaluation', N'REV_IMP_OFF',      2, 'FixedAsset',               NULL,   0),
        (15, 'AssetRevaluation', N'REV_RESERVE_UP',   1, 'FixedAsset',               NULL,   0),
        (16, 'AssetRevaluation', N'REV_RESERVE_UP',   2, 'RevaluationReserve',       N'105',  0),
        (17, 'AssetRevaluation', N'REV_RESERVE_DOWN', 1, 'RevaluationReserve',       N'105',  0),
        (18, 'AssetRevaluation', N'REV_RESERVE_DOWN', 2, 'FixedAsset',               NULL,   0),
        (19, 'AssetRevaluation', N'REV_GAIN',         1, 'FixedAsset',               NULL,   0),
        (20, 'AssetRevaluation', N'REV_GAIN',         2, 'RevaluationGain',          N'7813', 4),
        (21, 'AssetRevaluation', N'REV_LOSS',         1, 'RevaluationLoss',          N'6813', 4),
        (22, 'AssetRevaluation', N'REV_LOSS',         2, 'FixedAsset',               NULL,   0),
        -- Reclasificarea (pasul M4.6): soldurile trec din conturile grupei vechi (...Out) in cele ale grupei noi (...In): „21x nou = 21x vechi”,
        -- „28xx vechi = 28xx nou”, „29xx vechi = 29xx nou”, „105 vechi = 105 nou”.
        (23, 'ReclassGrossIn',         NULL, 1, 'FixedAsset',               NULL,   0),
        (24, 'ReclassGrossOut',        NULL, 2, 'FixedAsset',               NULL,   0),
        (25, 'ReclassDepreciationOut', NULL, 1, 'AccumulatedDepreciation',  NULL,   0),
        (26, 'ReclassDepreciationIn',  NULL, 2, 'AccumulatedDepreciation',  NULL,   0),
        (27, 'ReclassImpairmentOut',   NULL, 1, 'ImpairmentAllowance',      NULL,   0),
        (28, 'ReclassImpairmentIn',    NULL, 2, 'ImpairmentAllowance',      NULL,   0),
        (29, 'ReclassReserveOut',      NULL, 1, 'RevaluationReserve',       N'105',  0),
        (30, 'ReclassReserveIn',       NULL, 2, 'RevaluationReserve',       N'105',  0))
    AS x (LineNumber, Component, FilterType, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = 'MijlocFixModificat' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Bonul de miscare cu analitice pe loc si gestiune (02.15 M4 3.1, pasul M4.1b; MijlocFixMutat): fiecare suma vine de doua ori, cu analiticul nou
-- (...In) si cu cel vechi (...Out); contul e al grupei, cu sufixul analiticului (AccountingComponent.AccountAnalytic). „21x.nou = 21x.vechi”,
-- „28xx.vechi = 28xx.nou”, „29x.vechi = 29x.nou”; stornarea vine cu sumele de semn opus. Fara analitice, evenimentul nu are bloc de contare.
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT 'MijlocFixMutat', N'Mutarea mijloacelor fixe între analiticele de loc și gestiune', j.Id, 1, 1
FROM fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'MF' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'MijlocFixMutat');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'MijlocFixMutat' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, NULL, x.Side, x.AccountKey, NULL, 4, N'{DocumentNumber}'
FROM (VALUES
        (1, 'PlacementGrossIn',         1, 'FixedAsset'),
        (2, 'PlacementGrossOut',        2, 'FixedAsset'),
        (3, 'PlacementDepreciationOut', 1, 'AccumulatedDepreciation'),
        (4, 'PlacementDepreciationIn',  2, 'AccumulatedDepreciation'),
        (5, 'PlacementImpairmentOut',   1, 'ImpairmentAllowance'),
        (6, 'PlacementImpairmentIn',    2, 'ImpairmentAllowance'))
    AS x (LineNumber, Component, Side, AccountKey)
JOIN fin.PostingModel AS pm ON pm.EventType = 'MijlocFixMutat' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Repartizarea soldurilor pe analitice (02.15 M4 3.1, pasul M4.1c; MijloaceFixeRepartizate): aceleasi componente ca la bonul de miscare; ...Out vine
-- cu analiticul gol (contul sintetic al grupei), ...In cu analiticul fisei. Stornarea vine cu sumele de semn opus.
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT 'MijloaceFixeRepartizate', N'Repartizarea soldurilor mijloacelor fixe pe analitice', j.Id, 1, 1
FROM fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'MF' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'MijloaceFixeRepartizate');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'MijloaceFixeRepartizate' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, NULL, x.Side, x.AccountKey, NULL, 4, N'{DocumentNumber}'
FROM (VALUES
        (1, 'PlacementGrossIn',         1, 'FixedAsset'),
        (2, 'PlacementGrossOut',        2, 'FixedAsset'),
        (3, 'PlacementDepreciationOut', 1, 'AccumulatedDepreciation'),
        (4, 'PlacementDepreciationIn',  2, 'AccumulatedDepreciation'),
        (5, 'PlacementImpairmentOut',   1, 'ImpairmentAllowance'),
        (6, 'PlacementImpairmentIn',    2, 'ImpairmentAllowance'))
    AS x (LineNumber, Component, Side, AccountKey)
JOIN fin.PostingModel AS pm ON pm.EventType = 'MijloaceFixeRepartizate' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Iesirea mijloacelor fixe (02.15 M5 3.2-3.5, pasul M5.1; MijlocFixIesit, validarea si stornarea cu sumele de semn opus): componenta AssetDisposal pe
-- fisa, cu operatia: cota lunii iesirii scrisa de iesire „6811 = 28xx” (EXIT_DEPRECIATION, cu centrul de cost), amortizarea cumulata „28xx = 21x”,
-- deprecierea „29xx = 21x”, valoarea neta „6583 = 21x” (DISPOSAL_NET, cu centrul de cost), rezerva ramasa „105 = 1175”. Pasii M5.2-M5.6 adauga
-- liniile celorlalte iesiri, doar daca lipsesc. Jurnalul MF.
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT 'MijlocFixIesit', N'Ieșirea mijloacelor fixe', j.Id, 1, 1
FROM fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'MF' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'MijlocFixIesit');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'MijlocFixIesit' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, x.FilterType, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber}'
FROM (VALUES
        (1,  'AssetDisposal', N'EXIT_DEPRECIATION',     1, 'DepreciationExpense',        N'6811', 4),
        (2,  'AssetDisposal', N'EXIT_DEPRECIATION',     2, 'AccumulatedDepreciation',    NULL,    0),
        (3,  'AssetDisposal', N'DISPOSAL_DEPRECIATION', 1, 'AccumulatedDepreciation',    NULL,    0),
        (4,  'AssetDisposal', N'DISPOSAL_DEPRECIATION', 2, 'FixedAsset',                 NULL,    0),
        (5,  'AssetDisposal', N'DISPOSAL_IMPAIRMENT',   1, 'ImpairmentAllowance',        NULL,    0),
        (6,  'AssetDisposal', N'DISPOSAL_IMPAIRMENT',   2, 'FixedAsset',                 NULL,    0),
        (7,  'AssetDisposal', N'DISPOSAL_NET',          1, 'AssetDisposalExpense',       N'6583', 4),
        (8,  'AssetDisposal', N'DISPOSAL_NET',          2, 'FixedAsset',                 NULL,    0),
        (9,  'AssetDisposal', N'DISPOSAL_RESERVE',      1, 'RevaluationReserve',         N'105',  0),
        (10, 'AssetDisposal', N'DISPOSAL_RESERVE',      2, 'RealizedRevaluationSurplus', N'1175', 0))
    AS x (LineNumber, Component, FilterType, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = 'MijlocFixIesit' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Materialele recuperate la casare (02.15 M5 3.3, pasul M5.2): intrarea NIR-REC a Stocurilor (miscarea RECOVERY_IN) are contrapartida „7588” (cheia
-- RecoveredMaterialIncome), deci nota „3xx = 7588” (stocul dupa articol sau gestiune, ca la orice intrare). Se adauga variantei standard a modelului
-- MiscareStocValidata, doar daca lipseste, dupa ultima linie.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id) + 1, 'CounterIn', N'RECOVERY_IN', 2,
       'RecoveredMaterialIncome', a.Id, 20, N'{DocumentNumber}'
FROM fin.PostingModel AS pm
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = N'7588'
WHERE pm.EventType = 'MiscareStocValidata' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.Component = 'CounterIn' AND l.FilterOperationTypeCode = N'RECOVERY_IN');

-- Vanzarea mijloacelor fixe din factura FV-MF (02.15 M5 3.2 pasul 4, pasul M5.3): linia cu fisa are componenta „AssetSale” in locul venitului 707,
-- contata pe cheia AssetSaleIncome („4111 = 7583”, cu centrul de cost al fisei). Se adauga ambelor variante standard ale modelului FacturaEmisa, doar
-- daca lipseste, dupa ultima linie.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id) + 1, 'AssetSale', NULL, 2,
       'AssetSaleIncome', a.Id, 60, N'{DocumentNumber}'
FROM fin.PostingModel AS pm
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority IN (10, 90)
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = N'7583'
WHERE pm.EventType = 'FacturaEmisa'
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.Component = 'AssetSale');

-- Donatia si aportul mijloacelor fixe (02.15 M5 3.5, pasul M5.5; OMFP 1802 pct. 264 si 438, functiunea conturilor 261-265, 658 si 768): donatia
-- „6582 = 21x” (DONATION_NET, cu centrul de cost); aportul „26x = 21x” (CONTRIBUTION_NET), diferenta favorabila „26x = 768” si cea nefavorabila
-- „668 = 26x” (cu centrul de cost). Partea 26x e componenta AssetContribution, cu contul titlurilor ales pe document ca override (265 implicit).
-- Se adauga variantei standard a modelului MijlocFixIesit, doar daca lipsesc.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, x.FilterType, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber}'
FROM (VALUES
        (20, 'AssetDisposal',     N'DONATION_NET',      1, 'DonationExpense',       N'6582', 4),
        (21, 'AssetDisposal',     N'DONATION_NET',      2, 'FixedAsset',            NULL,    0),
        (22, 'AssetContribution', N'CONTRIBUTION_NET',  1, 'ContributedInvestment', N'265',  0),
        (23, 'AssetDisposal',     N'CONTRIBUTION_NET',  2, 'FixedAsset',            NULL,    0),
        (24, 'AssetContribution', N'CONTRIBUTION_GAIN', 1, 'ContributedInvestment', N'265',  0),
        (25, 'AssetDisposal',     N'CONTRIBUTION_GAIN', 2, 'AssetContributionGain', N'768',  4),
        (26, 'AssetDisposal',     N'CONTRIBUTION_LOSS', 1, 'AssetContributionLoss', N'668',  4),
        (27, 'AssetContribution', N'CONTRIBUTION_LOSS', 2, 'ContributedInvestment', N'265',  0))
    AS x (LineNumber, Component, FilterType, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = 'MijlocFixIesit' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Lipsa imputata (02.15 M5 3.4, pasul M5.6): componenta AssetCharge, „4282 = 7581” catre angajat (CHARGE_EMPLOYEE, analiticul angajatului din document)
-- si „461 = 7581” catre tert (CHARGE_THIRD_PARTY, cu partenerul), venitul cu centrul de cost. Fara TVA: suma imputata nu e in sfera TVA (normele
-- Codului fiscal pct. 7 alin. 5 si pct. 79 alin. 10); ajustarea TVA dedus o propune C4. Se adauga variantei standard a modelului MijlocFixIesit,
-- doar daca lipsesc.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, x.FilterType, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber}'
FROM (VALUES
        (30, 'AssetCharge', N'CHARGE_EMPLOYEE',    1, 'ChargeReceivableEmployee',   N'4282', 2),
        (31, 'AssetCharge', N'CHARGE_EMPLOYEE',    2, 'ChargeIncome',               N'7581', 4),
        (32, 'AssetCharge', N'CHARGE_THIRD_PARTY', 1, 'ChargeReceivableThirdParty', N'461',  1),
        (33, 'AssetCharge', N'CHARGE_THIRD_PARTY', 2, 'ChargeIncome',               N'7581', 4))
    AS x (LineNumber, Component, FilterType, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = 'MijlocFixIesit' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Reluarea la venituri la iesire (02.15 M7.8): soldul donatiei sau al plusului la inventar, componenta GrantRelease, „4753 = 7584” (DONATION) sau
-- „4754 = 7584” (COUNT_SURPLUS). Se adauga variantei standard a modelului MijlocFixIesit, doar daca lipsesc.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, x.FilterType, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber}'
FROM (VALUES
        (40, 'GrantRelease', N'DONATION',      1, 'DonationReceived',         N'4753', 0),
        (41, 'GrantRelease', N'COUNT_SURPLUS', 1, 'InventorySurplusReceived', N'4754', 0),
        (42, 'GrantRelease', NULL,             2, 'InvestmentSubsidyIncome',  N'7584', 4),
        -- Subventiile trecute pe fisa (raspunsul 14); numerele 60-62, pentru ca linia materialelor recuperate ia numarul urmator celui maxim.
        (60, 'GrantRelease', N'SUBSIDY_4751',  1, 'GovernmentSubsidy',        N'4751', 0),
        (61, 'GrantRelease', N'SUBSIDY_4752',  1, 'SubsidyLoan',              N'4752', 0),
        (62, 'GrantRelease', N'SUBSIDY_4758',  1, 'OtherSubsidy',             N'4758', 0))
    AS x (LineNumber, Component, FilterType, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = 'MijlocFixIesit' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Trecerea mijlocului fix in obiecte de inventar (02.15 M5 3.7, raspunsul 2 al expertului contabil; OMFP 1802, functiunea conturilor 303, 603 si
-- 1174): bunul nu iese din entitate, deci fara 6583. Valoarea neta „303 = 21x” (TO_OB_NET), apoi darea in folosinta in aceeasi zi „603 = 303”
-- (TO_OB_EXPENSE, cu centrul de cost) sau, la corectia unei erori din exercitiile anterioare, „1174 = 303” (TO_OB_PRIOR_YEARS). Se adauga variantei
-- standard a modelului MijlocFixIesit, doar daca lipsesc.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, x.FilterType, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber}'
FROM (VALUES
        (50, 'AssetDisposal', N'TO_OB_NET',         1, 'InventoryObjectStock',      N'303',  0),
        (51, 'AssetDisposal', N'TO_OB_NET',         2, 'FixedAsset',                NULL,    0),
        (52, 'AssetDisposal', N'TO_OB_EXPENSE',     1, 'InventoryObjectExpense',    N'603',  4),
        (53, 'AssetDisposal', N'TO_OB_EXPENSE',     2, 'InventoryObjectStock',      N'303',  0),
        (54, 'AssetDisposal', N'TO_OB_PRIOR_YEARS', 1, 'PriorYearsErrorCorrection', N'1174', 0),
        (55, 'AssetDisposal', N'TO_OB_PRIOR_YEARS', 2, 'InventoryObjectStock',      N'303',  0),
        -- Fara evidenta de folosinta (InUseTracking = 0; plan MF 5.3, punctul 10): numai inregistrarea valorica „8035” debit, partida simpla.
        (56, 'AssetDisposal', N'TO_OB_OFF_BALANCE', 1, 'InventoryObjectInUse',      N'8035', 0))
    AS x (LineNumber, Component, FilterType, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = 'MijlocFixIesit' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Darea in folosinta a obiectelor de inventar (02.15 M6 3.1, pasul M6.1; ObiectInventarDatInFolosinta): componenta InUseValue pe linia „8035” debit, in
-- partida simpla (cont in afara bilantului, OMFP 1802: nu intra in echilibrul notei); cheltuiala „603 = 303” o face bonul de consum. Cu analiticul pe
-- persoana (InUsePersonAnalytics) nota poarta angajatul. Stornarea vine cu suma de semn opus.
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT 'ObiectInventarDatInFolosinta', N'Darea în folosință a obiectelor de inventar', j.Id, 1, 1
FROM fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'MF' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'ObiectInventarDatInFolosinta');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'ObiectInventarDatInFolosinta' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, 1, 'InUseValue', NULL, 1, 'InventoryObjectInUse', a.Id, 2, N'{DocumentNumber}'
FROM fin.PostingModel AS pm
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = N'8035'
WHERE pm.EventType = 'ObiectInventarDatInFolosinta' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = 1);

-- Iesirea din folosinta a obiectelor de inventar (02.15 M6 3.3, pasul M6.3; ObiectInventarScosDinFolosinta): casarea si lipsa scad evidenta, componenta
-- InUseValue pe „8035” credit (partida simpla, fara cheltuiala noua: costul s-a recunoscut la dare); lipsa imputata are componenta InUseCharge,
-- „4282 = 7581” catre angajat (CHARGE_EMPLOYEE) si „461 = 7581” catre tert (CHARGE_THIRD_PARTY, cu partenerul), fara TVA, ca la mijloacele fixe (M5.6).
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT 'ObiectInventarScosDinFolosinta', N'Scoaterea din folosință a obiectelor de inventar', j.Id, 1, 1
FROM fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'MF' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'ObiectInventarScosDinFolosinta');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'ObiectInventarScosDinFolosinta' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, x.FilterType, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber}'
FROM (VALUES
        (1, 'InUseValue',  NULL,                  2, 'InventoryObjectInUse',       N'8035', 2),
        (2, 'InUseCharge', N'CHARGE_EMPLOYEE',    1, 'ChargeReceivableEmployee',   N'4282', 2),
        (3, 'InUseCharge', N'CHARGE_EMPLOYEE',    2, 'ChargeIncome',               N'7581', 4),
        (4, 'InUseCharge', N'CHARGE_THIRD_PARTY', 1, 'ChargeReceivableThirdParty', N'461',  1),
        (5, 'InUseCharge', N'CHARGE_THIRD_PARTY', 2, 'ChargeIncome',               N'7581', 4))
    AS x (LineNumber, Component, FilterType, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType = 'ObiectInventarScosDinFolosinta' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Mutarea obiectelor de inventar cu analiticul pe persoana (02.15 M6 3.2, plan 5.1; ObiectInventarMutat): componenta InUseValue TRANSFER_OUT pe „8035”
-- credit cu vechiul detinator si TRANSFER_IN pe „8035” debit cu noul detinator (partida simpla). Fara analitic, evenimentul vine fara nota.
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT 'ObiectInventarMutat', N'Mutarea obiectelor de inventar între persoane', j.Id, 1, 1
FROM fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'MF' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'ObiectInventarMutat');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'ObiectInventarMutat' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, 'InUseValue', x.FilterType, x.Side, 'InventoryObjectInUse', a.Id, 2, N'{DocumentNumber}'
FROM (VALUES (1, N'TRANSFER_OUT', 2), (2, N'TRANSFER_IN', 1)) AS x (LineNumber, FilterType, Side)
JOIN fin.PostingModel AS pm ON pm.EventType = 'ObiectInventarMutat' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = N'8035'
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);

-- Contul implicit al liniilor livrate pe InventoryObjectInUse trece de pe 8039 pe 8035 (decizia din 12.12.2026).
UPDATE l SET DefaultAccountId = inv.Id
FROM fin.PostingModelLine AS l
JOIN fin.PostingModelVariant AS pv ON pv.Id = l.VariantId
JOIN fin.PostingModel AS pm ON pm.Id = pv.ModelId AND pm.IsSystem = 1
JOIN fin.GlAccount AS old ON old.Id = l.DefaultAccountId AND old.ChartId = @Chart AND old.Code = N'8039'
JOIN fin.GlAccount AS inv ON inv.ChartId = @Chart AND inv.Code = N'8035'
WHERE l.AccountKey = 'InventoryObjectInUse';

-- Bunurile tertilor (02.15 M6 3.6, pasul M6.7; BunTertMiscat): intrarea in evidenta pe „8031” (luate cu chirie sau leasing operational) ori „8033”
-- (primite in pastrare, custodie sau comodat) debit, iesirea (restituirea) credit, in partida simpla (in afara bilantului, OMFP 1802). Anularea unei
-- intrari vine cu suma de semn opus pe componenta intrarii.
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
SELECT 'BunTertMiscat', N'Bunurile terților în evidență', j.Id, 1, 1
FROM fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'MF' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'BunTertMiscat');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'BunTertMiscat' AND pm.IsSystem = 1
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant AS v WHERE v.ModelId = pm.Id AND v.Priority = 90);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, x.LineNumber, x.Component, NULL, x.Side, x.AccountKey, a.Id, 2, N'{DocumentNumber}'
FROM (VALUES
        (1, 'ThirdPartyRentedIn',   1, 'ThirdPartyAssetsRented',  N'8031'),
        (2, 'ThirdPartyRentedOut',  2, 'ThirdPartyAssetsRented',  N'8031'),
        (3, 'ThirdPartyCustodyIn',  1, 'ThirdPartyAssetsCustody', N'8033'),
        (4, 'ThirdPartyCustodyOut', 2, 'ThirdPartyAssetsCustody', N'8033'))
    AS x (LineNumber, Component, Side, AccountKey, DefaultCode)
JOIN fin.PostingModel AS pm ON pm.EventType = 'BunTertMiscat' AND pm.IsSystem = 1
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.LineNumber = x.LineNumber);
