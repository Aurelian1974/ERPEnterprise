-- Stocuri, S6.3: finalizarea inventarului (02.05, S6 3.9): procesul-verbal semnat (atasament), numarul documentului de diferente DI, data
-- contabila, documentul SL al corectiilor de lot, miscarile diferentelor si propunerile de depreciere.

ALTER TABLE inv.InventoryCount ADD
    MinutesFileId    int           NULL,      -- procesul-verbal semnat (core.Attachment)
    DifferenceNumber nvarchar(40)  NULL,      -- numarul documentului DI
    AccountingDate   date          NULL,      -- data contabila a diferentelor (data de referinta sau prima zi a primei luni deschise)
    LotChangeId      int           NULL,
    FinalizedAt      datetime2(3)  NULL,
    FinalizedBy      int           NULL;
GO

ALTER TABLE inv.InventoryCount ADD CONSTRAINT FK_InventoryCount_MinutesFile FOREIGN KEY (MinutesFileId) REFERENCES core.Attachment (Id);
ALTER TABLE inv.InventoryCount ADD CONSTRAINT FK_InventoryCount_DecisionFile FOREIGN KEY (DecisionFileId) REFERENCES core.Attachment (Id);
ALTER TABLE inv.InventoryCount ADD CONSTRAINT FK_InventoryCount_LotChange FOREIGN KEY (LotChangeId) REFERENCES inv.LotChange (Id);
CREATE INDEX IX_InventoryCount_MinutesFileId ON inv.InventoryCount (MinutesFileId) WHERE MinutesFileId IS NOT NULL;
CREATE INDEX IX_InventoryCount_DecisionFileId ON inv.InventoryCount (DecisionFileId) WHERE DecisionFileId IS NOT NULL;
CREATE INDEX IX_InventoryCount_LotChangeId ON inv.InventoryCount (LotChangeId) WHERE LotChangeId IS NOT NULL;
GO

-- Propunerea de depreciere a comisiei (S6 3.8): procentul si motivul, trimise la C2 la finalizare.
ALTER TABLE inv.InventoryDifference ADD
    DepreciationPct    decimal(5,2)  NULL,
    DepreciationReason nvarchar(400) NULL;
GO

ALTER TABLE inv.InventoryDifference ADD CONSTRAINT CK_InventoryDifference_Depreciation
    CHECK (IsDepreciationProposal = 0 OR (DepreciationPct > 0 AND DepreciationPct <= 100 AND DepreciationReason IS NOT NULL));
GO

-- Documentul SL generat de un inventar (S6 3.6): miscarile lui trec de blocarea gestiunii, ca diferentele.
ALTER TABLE inv.LotChange ADD InventoryCountId bigint NULL CONSTRAINT FK_LotChange_InventoryCount REFERENCES inv.InventoryCount (Id);
GO

CREATE INDEX IX_LotChange_InventoryCountId ON inv.LotChange (InventoryCountId) WHERE InventoryCountId IS NOT NULL;
GO

CREATE TYPE inv.tt_DifferenceMovement AS TABLE (
    InventoryDifferenceId bigint NOT NULL,
    MovementId            bigint NOT NULL,
    PRIMARY KEY (InventoryDifferenceId, MovementId)
);
GO
