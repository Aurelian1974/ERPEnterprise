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
    (13, 'AssetCost', N'FINANCE_LEASE',  2, 'LeaseLiability',           N'167',  0)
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
