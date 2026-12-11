-- Materialele recuperate la casare (02.15 M5 3.3, pasul M5.2): articolul (varianta stocabila), cantitatea in UM de baza, pretul de valorificare si valoarea
-- (calculata in C#). Gestiunea si intrarea NIR-REC creata la validare (documentul de stoc al Stocurilor, fara cheie straina intre module: legatura o tine portul
-- IRecoveredMaterialIntakePort) stau pe document. Un singur rand pe varianta.
ALTER TABLE fa.AssetDisposal ADD
    RecoveryWarehouseId       int            NULL,
    RecoveryStockDocumentId   int            NULL,
    RecoveryStockNumber       nvarchar(40)   NULL;
GO

CREATE TABLE fa.AssetDisposalRecovery (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetDisposalRecovery PRIMARY KEY,
    AssetDisposalId    bigint            NOT NULL CONSTRAINT FK_AssetDisposalRecovery_Disposal REFERENCES fa.AssetDisposal(Id),
    LineNumber         smallint          NOT NULL,
    ItemVariantId      int               NOT NULL CONSTRAINT FK_AssetDisposalRecovery_Variant REFERENCES core.ItemVariant(Id),
    Qty                decimal(19,6)     NOT NULL CONSTRAINT CK_AssetDisposalRecovery_Qty CHECK (Qty > 0),
    UnitPrice          decimal(19,6)     NOT NULL CONSTRAINT CK_AssetDisposalRecovery_Price CHECK (UnitPrice >= 0),
    Amount             decimal(19,2)     NOT NULL CONSTRAINT CK_AssetDisposalRecovery_Amount CHECK (Amount >= 0)
);
GO

CREATE UNIQUE INDEX UX_AssetDisposalRecovery_Doc_LineNumber ON fa.AssetDisposalRecovery (AssetDisposalId, LineNumber);
CREATE UNIQUE INDEX UX_AssetDisposalRecovery_Doc_Variant ON fa.AssetDisposalRecovery (AssetDisposalId, ItemVariantId);
CREATE INDEX IX_AssetDisposalRecovery_Variant ON fa.AssetDisposalRecovery (ItemVariantId);
GO

CREATE TYPE fa.AssetDisposalRecoveryList AS TABLE (
    ItemVariantId   int             NOT NULL PRIMARY KEY,
    Qty             decimal(19,6)   NOT NULL,
    UnitPrice       decimal(19,6)   NOT NULL,
    Amount          decimal(19,2)   NOT NULL
);
GO
