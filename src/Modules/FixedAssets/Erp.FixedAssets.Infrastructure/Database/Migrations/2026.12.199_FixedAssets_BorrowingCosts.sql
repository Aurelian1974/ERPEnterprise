-- Dobanda capitalizabila a investitiei in curs (02.15 M2 3.5, pasul M2.5b). Politica firmei CapitalizeBorrowingCostsInBook: 1 = dobanda intra si in BOOK
-- („231.INV = 722”), 0 = doar in IFRS. Costul doar IFRS (IfrsOnly, numai dobanda) nu intra in acumulatul BOOK; il tin separat IfrsOnlyAmount si IfrsOnlySettled,
-- iar linia intrarii MFI-INC poarta partea ei (IfrsExtraValue), adaugata la valoarea de intrare a regimului IFRS la validare.
ALTER TABLE fa.FixedAssetSettings ADD
    CapitalizeBorrowingCostsInBook bit NOT NULL CONSTRAINT DF_FixedAssetSettings_CapitalizeBorrowingCostsInBook DEFAULT (0);
GO

ALTER TABLE fa.ConstructionCost ADD
    IfrsOnly bit NOT NULL CONSTRAINT DF_ConstructionCost_IfrsOnly DEFAULT (0);
GO

ALTER TABLE fa.ConstructionCost ADD CONSTRAINT CK_ConstructionCost_IfrsOnly CHECK (IfrsOnly = 0 OR CostKind = 4);
GO

ALTER TABLE fa.ConstructionInProgress ADD
    IfrsOnlyAmount  decimal(19,2) NOT NULL CONSTRAINT DF_ConstructionInProgress_IfrsOnlyAmount DEFAULT (0),
    IfrsOnlySettled decimal(19,2) NOT NULL CONSTRAINT DF_ConstructionInProgress_IfrsOnlySettled DEFAULT (0);
GO

ALTER TABLE fa.ConstructionInProgress ADD CONSTRAINT CK_ConstructionInProgress_IfrsOnly
    CHECK (IfrsOnlyAmount >= 0 AND IfrsOnlySettled >= 0 AND IfrsOnlySettled <= IfrsOnlyAmount);
GO

ALTER TABLE fa.AssetIntakeLine ADD
    IfrsExtraValue decimal(19,4) NOT NULL CONSTRAINT DF_AssetIntakeLine_IfrsExtraValue DEFAULT (0)
        CONSTRAINT CK_AssetIntakeLine_IfrsExtraValue CHECK (IfrsExtraValue >= 0);
GO
