-- Cheile si rolurile de cont ale Mijloacelor fixe (02.15 M1 3.9; 02.02 C2 3.3, precizarea din 27.11.2026; MIG-06). Lantul: override pe linie →
-- grupa de mijloace fixe (fa.AssetGroup, prin IAssetGroupAccountSource) → rol → contul implicit al modelului. Modelele de contare vin cu partile
-- care publica evenimentele (M2–M6). Rolurile se pun doar pentru conturile existente in planul livrat; firma le poate inlocui cu ale ei.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE fin.AccountKey AS target
USING (VALUES
    ('FixedAsset',                 N'Contul de imobilizare (21x, 20x)',                 N'Override → grupa de mijloace fixe → implicit'),
    ('AccumulatedDepreciation',    N'Amortizarea imobilizării (28xx)',                  N'Override → grupa de mijloace fixe → implicit'),
    ('DepreciationExpense',        N'Cheltuieli cu amortizarea (6811)',                 N'Override → grupa de mijloace fixe → rolul DepreciationExpense → implicit'),
    ('ImpairmentAllowance',        N'Ajustări pentru deprecierea imobilizărilor (29xx)', N'Override → grupa de mijloace fixe → implicit'),
    ('ImpairmentExpense',          N'Cheltuieli cu ajustările pentru depreciere (6813)', N'Override → rolul ImpairmentExpense → implicit'),
    ('ImpairmentReversalIncome',   N'Venituri din ajustări pentru depreciere (7813)',    N'Override → rolul ImpairmentReversal → implicit'),
    ('RevaluationReserve',         N'Rezerve din reevaluare (105)',                     N'Override → grupa de mijloace fixe → rolul RevaluationReserve → implicit'),
    ('RealizedRevaluationSurplus', N'Surplusul realizat din rezerve din reevaluare (1175)', N'Override → rolul RealizedRevaluationSurplus → implicit'),
    ('RevaluationLoss',            N'Cheltuiala din reevaluare',                        N'Override → rolul RevaluationLoss → implicit'),
    ('RevaluationGain',            N'Venitul din reevaluare',                           N'Override → rolul RevaluationGain → implicit'),
    ('AssetDisposalExpense',       N'Cheltuieli privind activele cedate (6583)',        N'Override → rolul AssetDisposalExpense → implicit'),
    ('AssetSaleIncome',            N'Venituri din vânzarea activelor (7583)',           N'Override → rolul AssetSaleIncome → implicit'),
    ('ConstructionInProgress',     N'Imobilizări în curs (231.INV)',                        N'Override → grupa de investiții în curs → rolul ConstructionInProgress → implicit'),
    ('OwnProductionAssetIncome',   N'Venituri din producția de imobilizări (722, 721)', N'Override → rolul OwnProductionAssetIncome → implicit'),
    ('AssetSupplierPayable',       N'Furnizori de imobilizări (404)',                   N'Override → rolul AssetSupplierPayable → implicit'),
    ('AssetPendingIntake',         N'Imobilizări de preluat (231.PRL)',                 N'Override → rolul AssetPendingIntake → implicit'),
    ('LeaseLiability',             N'Datoria de leasing financiar (167)',               N'Override → rolul LeaseLiability → implicit'),
    ('InventoryObjectInUse',       N'Obiecte de inventar în folosință (8035)',          N'Override → rolul InventoryObjectInUse → implicit'),
    ('ContributionInKind',         N'Aport în natură (456)',                            N'Override → rolul ContributionInKind → implicit'),
    ('DonationReceived',           N'Donații primite (4753)',                           N'Override → rolul DonationReceived → implicit'),
    -- Plusul la inventar si reluarea la venituri a donatiilor si plusurilor (02.15 M7.8; OMFP 1802 pct. 394 alin. (3), functiunea contului 475).
    ('InventorySurplusReceived',   N'Plusuri de inventar de natura imobilizărilor (4754)', N'Override → rolul InventorySurplusReceived → implicit'),
    ('InvestmentSubsidyIncome',    N'Venituri din subvenții pentru investiții (7584)',  N'Override → rolul InvestmentSubsidyIncome → implicit'),
    ('RecoveredMaterialIncome',    N'Venituri din materialele recuperate la casare (7588)', N'Override → rolul RecoveredMaterialIncome → implicit'),
    ('DonationExpense',            N'Donații acordate (6582)',                          N'Override → rolul DonationExpense → implicit'),
    ('ContributedInvestment',      N'Titlurile primite pentru aport (261-265)',         N'Override (contul ales pe document) → rolul ContributedInvestment → implicit'),
    ('AssetContributionGain',      N'Diferența favorabilă la aport (768)',              N'Override → rolul AssetContributionGain → implicit'),
    ('AssetContributionLoss',      N'Diferența nefavorabilă la aport (668)',            N'Override → rolul AssetContributionLoss → implicit'),
    ('ChargeReceivableEmployee',   N'Creanța din imputarea către angajat (4282)',        N'Override → rolul ChargeReceivableEmployee → implicit'),
    ('ChargeReceivableThirdParty', N'Creanța din imputarea către terț (461)',            N'Override → rolul ChargeReceivableThirdParty → implicit'),
    ('ChargeIncome',               N'Venitul din imputarea lipsurilor (7581)',          N'Override → rolul ChargeIncome → implicit'),
    -- Bunurile tertilor (02.15 M6 3.6, pasul M6.7), in afara bilantului.
    ('ThirdPartyAssetsRented',     N'Imobilizări corporale luate cu chirie (8031)',     N'Override → rolul ThirdPartyAssetsRented → implicit'),
    ('ThirdPartyAssetsCustody',    N'Valori materiale primite în păstrare sau custodie (8033)', N'Override → rolul ThirdPartyAssetsCustody → implicit'),
    -- Trecerea în obiecte de inventar (02.15 M5 3.7, răspunsul 2 al expertului contabil).
    ('InventoryObjectStock',       N'Materiale de natura obiectelor de inventar (303)', N'Override → rolul InventoryObjectStock → implicit'),
    ('InventoryObjectExpense',     N'Cheltuieli cu obiectele de inventar (603)',        N'Override → rolul InventoryObjectExpense → implicit'),
    ('PriorYearsErrorCorrection',  N'Rezultatul reportat din corectarea erorilor contabile (1174)', N'Override → rolul PriorYearsErrorCorrection → implicit'),
    -- Subvențiile pentru investiții trecute pe fișă (02.15 M7.8, răspunsul 14 al expertului contabil).
    ('GovernmentSubsidy',          N'Subvenții guvernamentale pentru investiții (4751)', N'Override → rolul GovernmentSubsidy → implicit'),
    ('SubsidyLoan',                N'Împrumuturi nerambursabile cu caracter de subvenții (4752)', N'Override → rolul SubsidyLoan → implicit'),
    ('OtherSubsidy',               N'Alte sume primite cu caracter de subvenții (4758)', N'Override → rolul OtherSubsidy → implicit')
) AS source (Code, Name, Chain)
ON target.Code = source.Code
WHEN MATCHED AND (target.Name <> source.Name OR target.Chain <> source.Chain) THEN UPDATE SET Name = source.Name, Chain = source.Chain
WHEN NOT MATCHED BY TARGET THEN INSERT (Code, Name, Chain) VALUES (source.Code, source.Name, source.Chain);

DECLARE @Chart int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

-- Analiticele livrate ale lui 231 (precizare M2.4): 231.INV investițiile în curs propriu-zise (cheia ConstructionInProgress, cu proiectul obligatoriu, moștenit de la 231)
-- și 231.PRL imobilizările facturate încă nepreluate în registru (cheia AssetPendingIntake; proiectul opțional, contare doar automată). 231 devine sintetic, nepostabil.
INSERT INTO fin.GlAccount (ChartId, Code, Name, ParentId, Level, AccountType, IsOffBalance, IsManagement, ClosingTarget, ManualPosting, SaftAccountCode, IsSystem, IsActive,
    CreatedBy)
SELECT @Chart, v.Code, v.Name, p.Id, p.Level + 1, p.AccountType, 0, 0, p.ClosingTarget, v.ManualPosting, p.Code, 1, 1, 1
FROM (VALUES (N'231.INV', N'Investiții în curs de execuție', 1), (N'231.PRL', N'Imobilizări de preluat în registru', 0)) AS v (Code, Name, ManualPosting)
JOIN fin.GlAccount AS p ON p.ChartId = @Chart AND p.Code = N'231' AND p.CompanyId IS NULL
WHERE NOT EXISTS (SELECT 1 FROM fin.GlAccount AS x WHERE x.ChartId = @Chart AND x.CodeKey = UPPER(v.Code));

EXEC fin.usp_GlAccount_RefreshPostable @ChartId = @Chart;

INSERT INTO fin.GlAccountDimensionRule (AccountId, DimensionType, Mode, CreatedBy)
SELECT a.Id, 'PROJECT', 1, 1
FROM fin.GlAccount AS a
WHERE a.ChartId = @Chart AND a.Code = N'231.PRL'
  AND NOT EXISTS (SELECT 1 FROM fin.GlAccountDimensionRule AS r WHERE r.AccountId = a.Id AND r.DimensionType = 'PROJECT');

-- Rolul livrat InventoryObjectInUse trece de pe 8039 (alte valori) pe 8035 (stocuri de natura obiectelor de inventar date în folosință, OMFP 1802;
-- decizia din 12.12.2026); atribuirile proprii ale firmelor rămân neschimbate.
UPDATE r SET AccountId = inv.Id, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
FROM fin.GlAccountRoleAssignment AS r
JOIN fin.GlAccount AS old ON old.Id = r.AccountId AND old.ChartId = @Chart AND old.Code = N'8039'
JOIN fin.GlAccount AS inv ON inv.ChartId = @Chart AND inv.Code = N'8035'
WHERE r.CompanyId IS NULL AND r.Role = 'InventoryObjectInUse';

-- Rolul livrat ConstructionInProgress pus pe 231 înainte de analitice trece pe 231.INV.
UPDATE r SET AccountId = inv.Id, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
FROM fin.GlAccountRoleAssignment AS r
JOIN fin.GlAccount AS old ON old.Id = r.AccountId AND old.ChartId = @Chart AND old.Code = N'231'
JOIN fin.GlAccount AS inv ON inv.ChartId = @Chart AND inv.Code = N'231.INV'
WHERE r.CompanyId IS NULL AND r.Role = 'ConstructionInProgress';

INSERT INTO fin.GlAccountRoleAssignment (CompanyId, Role, AccountId, ValidFrom, CreatedBy)
SELECT NULL, v.Role, a.Id, '20000101', 1
FROM (VALUES ('DepreciationExpense', N'6811'), ('ImpairmentExpense', N'6813'), ('ImpairmentReversal', N'7813'), ('RevaluationReserve', N'105'),
             ('RealizedRevaluationSurplus', N'1175'), ('RevaluationLoss', N'6813'), ('RevaluationGain', N'7813'), ('AssetDisposalExpense', N'6583'),
             ('AssetSaleIncome', N'7583'), ('ConstructionInProgress', N'231.INV'), ('OwnProductionAssetIncome', N'722'), ('AssetSupplierPayable', N'404'),
             ('AssetPendingIntake', N'231.PRL'), ('LeaseLiability', N'167'), ('InventoryObjectInUse', N'8035'), ('ContributionInKind', N'456'),
             ('DonationReceived', N'4753'), ('RecoveredMaterialIncome', N'7588'), ('DonationExpense', N'6582'), ('ContributedInvestment', N'265'),
             ('AssetContributionGain', N'768'), ('AssetContributionLoss', N'668'), ('ChargeReceivableEmployee', N'4282'),
             ('ChargeReceivableThirdParty', N'461'), ('ChargeIncome', N'7581'), ('ThirdPartyAssetsRented', N'8031'),
             ('ThirdPartyAssetsCustody', N'8033'), ('InventorySurplusReceived', N'4754'), ('InvestmentSubsidyIncome', N'7584'),
             ('RecoveredMaterialStock', N'3028'), ('InventoryObjectStock', N'303'), ('InventoryObjectExpense', N'603'),
             ('PriorYearsErrorCorrection', N'1174'), ('GovernmentSubsidy', N'4751'), ('SubsidyLoan', N'4752'), ('OtherSubsidy', N'4758')) AS v (Role, Code)
JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = v.Code
WHERE NOT EXISTS (SELECT 1 FROM fin.GlAccountRoleAssignment AS r WHERE r.CompanyId IS NULL AND r.Role = v.Role AND r.PartnerKind IS NULL
                  AND r.CurrencyCode IS NULL);
