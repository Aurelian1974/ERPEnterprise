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
    ('ConstructionInProgress',     N'Imobilizări în curs (231)',                        N'Override → grupa de investiții în curs → rolul ConstructionInProgress → implicit'),
    ('OwnProductionAssetIncome',   N'Venituri din producția de imobilizări (722, 721)', N'Override → rolul OwnProductionAssetIncome → implicit'),
    ('AssetSupplierPayable',       N'Furnizori de imobilizări (404)',                   N'Override → rolul AssetSupplierPayable → implicit'),
    ('AssetPendingIntake',         N'Imobilizări de preluat (231.PRL)',                 N'Override → rolul AssetPendingIntake → implicit'),
    ('LeaseLiability',             N'Datoria de leasing financiar (167)',               N'Override → rolul LeaseLiability → implicit'),
    ('InventoryObjectInUse',       N'Obiecte de inventar în folosință (8039)',          N'Override → rolul InventoryObjectInUse → implicit'),
    ('ContributionInKind',         N'Aport în natură (456)',                            N'Override → rolul ContributionInKind → implicit'),
    ('DonationReceived',           N'Donații primite (4753)',                           N'Override → rolul DonationReceived → implicit')
) AS source (Code, Name, Chain)
ON target.Code = source.Code
WHEN MATCHED AND (target.Name <> source.Name OR target.Chain <> source.Chain) THEN UPDATE SET Name = source.Name, Chain = source.Chain
WHEN NOT MATCHED BY TARGET THEN INSERT (Code, Name, Chain) VALUES (source.Code, source.Name, source.Chain);

DECLARE @Chart int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

INSERT INTO fin.GlAccountRoleAssignment (CompanyId, Role, AccountId, ValidFrom, CreatedBy)
SELECT NULL, v.Role, a.Id, '20000101', 1
FROM (VALUES ('DepreciationExpense', N'6811'), ('ImpairmentExpense', N'6813'), ('ImpairmentReversal', N'7813'), ('RevaluationReserve', N'105'),
             ('RealizedRevaluationSurplus', N'1175'), ('RevaluationLoss', N'6813'), ('RevaluationGain', N'7813'), ('AssetDisposalExpense', N'6583'),
             ('AssetSaleIncome', N'7583'), ('ConstructionInProgress', N'231'), ('OwnProductionAssetIncome', N'722'), ('AssetSupplierPayable', N'404'),
             ('AssetPendingIntake', N'231.PRL'), ('LeaseLiability', N'167'), ('InventoryObjectInUse', N'8039'), ('ContributionInKind', N'456'),
             ('DonationReceived', N'4753')) AS v (Role, Code)
JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = v.Code
WHERE NOT EXISTS (SELECT 1 FROM fin.GlAccountRoleAssignment AS r WHERE r.CompanyId IS NULL AND r.Role = v.Role AND r.PartnerKind IS NULL
                  AND r.CurrencyCode IS NULL);
