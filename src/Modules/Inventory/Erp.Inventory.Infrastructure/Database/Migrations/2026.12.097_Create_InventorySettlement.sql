-- Stocuri, S6.2: stabilirea cauzelor diferentelor de inventar (02.05, S6 3.5–3.7): normele de perisabilitate, grupele de sortimente
-- confundabile, perechile minus ↔ plus (compensari si corectii de lot), imputarile pe persoane, pretul de inlocuire si aprobarea peste prag.

ALTER TABLE inv.InventoryCount ADD
    SettledAt   datetime2(3) NULL,
    SettledBy   int          NULL,
    ApprovedAt  datetime2(3) NULL,
    ApprovedBy  int          NULL;
GO

ALTER TABLE inv.InventoryDifference ADD
    ReplacementPrice decimal(19,6) NULL,      -- valoarea de inlocuire pe unitate, fara TVA (implicit costul unitar)
    ShrinkageNormId  int           NULL,
    SettledQty       AS (ShrinkageQty + CompensatedQty + LotCorrectionQty + ChargeableQty + NonChargeableQty);
GO

-- Normele de perisabilitate (S6 3.5): pe articol (prioritar) sau pe grupa de articole, optional pe tipul gestiunii, cu istoric.
CREATE TABLE inv.ShrinkageNorm (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ShrinkageNorm PRIMARY KEY,
    CompanyId        int            NOT NULL CONSTRAINT FK_ShrinkageNorm_Company REFERENCES core.Company (Id),
    ItemGroupId      int            NULL CONSTRAINT FK_ShrinkageNorm_ItemGroup REFERENCES core.ItemGroup (Id),
    ItemId           int            NULL CONSTRAINT FK_ShrinkageNorm_Item REFERENCES core.Item (Id),
    WarehouseKind    tinyint        NULL,      -- 1 depozit, 2 magazin; NULL = oricare
    GroupKey         AS ISNULL(ItemGroupId, 0) PERSISTED,
    ItemKey          AS ISNULL(ItemId, 0) PERSISTED,
    WarehouseKindKey AS ISNULL(WarehouseKind, 0) PERSISTED,
    [Percent]        decimal(7,4)   NOT NULL,
    Base             tinyint        NOT NULL CONSTRAINT DF_ShrinkageNorm_Base DEFAULT (1),   -- 1 iesirile din perioada, 2 stocul mediu
    LegalReference   nvarchar(400)  NULL,
    ValidFrom        date           NOT NULL,
    ValidTo          date           NULL,
    CreatedAt        datetime2(3)   NOT NULL CONSTRAINT DF_ShrinkageNorm_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy        int            NOT NULL,
    ModifiedAt       datetime2(3)   NULL,
    ModifiedBy       int            NULL,
    RowVersion       rowversion     NOT NULL,
    CONSTRAINT CK_ShrinkageNorm_Target CHECK ((ItemGroupId IS NULL AND ItemId IS NOT NULL) OR (ItemGroupId IS NOT NULL AND ItemId IS NULL)),
    CONSTRAINT CK_ShrinkageNorm_Percent CHECK ([Percent] > 0 AND [Percent] <= 100),
    CONSTRAINT CK_ShrinkageNorm_Base CHECK (Base IN (1, 2)),
    CONSTRAINT CK_ShrinkageNorm_Kind CHECK (WarehouseKind IS NULL OR WarehouseKind IN (1, 2)),
    CONSTRAINT CK_ShrinkageNorm_Validity CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom)
);
CREATE UNIQUE INDEX UX_ShrinkageNorm_Key ON inv.ShrinkageNorm (CompanyId, GroupKey, ItemKey, WarehouseKindKey, ValidFrom);
CREATE INDEX IX_ShrinkageNorm_ItemId ON inv.ShrinkageNorm (ItemId) WHERE ItemId IS NOT NULL;
CREATE INDEX IX_ShrinkageNorm_ItemGroupId ON inv.ShrinkageNorm (ItemGroupId) WHERE ItemGroupId IS NOT NULL;
GO

-- Grupele de sortimente confundabile (S6 3.6), aprobate prin decizie, cu valabilitate.
CREATE TABLE inv.ConfusableGroup (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ConfusableGroup PRIMARY KEY,
    CompanyId    int            NOT NULL CONSTRAINT FK_ConfusableGroup_Company REFERENCES core.Company (Id),
    Code         nvarchar(20)   NOT NULL,
    Name         nvarchar(200)  NOT NULL,
    DecisionNo   nvarchar(40)   NULL,
    DecisionDate date           NULL,
    ValidFrom    date           NOT NULL,
    ValidTo      date           NULL,
    CreatedAt    datetime2(3)   NOT NULL CONSTRAINT DF_ConfusableGroup_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy    int            NOT NULL,
    ModifiedAt   datetime2(3)   NULL,
    ModifiedBy   int            NULL,
    RowVersion   rowversion     NOT NULL,
    CONSTRAINT CK_ConfusableGroup_Validity CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom)
);
CREATE UNIQUE INDEX UX_ConfusableGroup_Code ON inv.ConfusableGroup (CompanyId, Code);

CREATE TABLE inv.ConfusableGroupItem (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ConfusableGroupItem PRIMARY KEY,
    ConfusableGroupId int NOT NULL CONSTRAINT FK_ConfusableGroupItem_Group REFERENCES inv.ConfusableGroup (Id) ON DELETE CASCADE,
    ItemVariantId     int NOT NULL CONSTRAINT FK_ConfusableGroupItem_ItemVariant REFERENCES core.ItemVariant (Id)
);
CREATE UNIQUE INDEX UX_ConfusableGroupItem ON inv.ConfusableGroupItem (ConfusableGroupId, ItemVariantId);
CREATE INDEX IX_ConfusableGroupItem_ItemVariantId ON inv.ConfusableGroupItem (ItemVariantId);
GO

-- Perechile minus ↔ plus (S6 3.6): 1 compensare intre sortimente confundabile (diferenta de valoare imputabila), 2 corectie de lot pe
-- acelasi articol (documentul SL la finalizare).
CREATE TABLE inv.InventoryCompensation (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventoryCompensation PRIMARY KEY,
    InventoryCountId  bigint         NOT NULL CONSTRAINT FK_InventoryCompensation_Count REFERENCES inv.InventoryCount (Id),
    Kind              tinyint        NOT NULL,
    MinusDifferenceId bigint         NOT NULL CONSTRAINT FK_InventoryCompensation_Minus REFERENCES inv.InventoryDifference (Id),
    PlusDifferenceId  bigint         NOT NULL CONSTRAINT FK_InventoryCompensation_Plus REFERENCES inv.InventoryDifference (Id),
    ConfusableGroupId int            NULL CONSTRAINT FK_InventoryCompensation_Group REFERENCES inv.ConfusableGroup (Id),
    Qty               decimal(19,6)  NOT NULL,
    MinusUnitCost     decimal(19,6)  NOT NULL,
    PlusUnitCost      decimal(19,6)  NOT NULL,
    ValueDiff         AS CAST(CASE WHEN Kind = 1 AND Qty * (MinusUnitCost - PlusUnitCost) > 0
                              THEN ROUND(Qty * (MinusUnitCost - PlusUnitCost), 2) ELSE 0 END AS decimal(19,2)) PERSISTED,
    IsProposed        bit            NOT NULL CONSTRAINT DF_InventoryCompensation_Proposed DEFAULT (0),
    CreatedAt         datetime2(3)   NOT NULL CONSTRAINT DF_InventoryCompensation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int            NOT NULL,
    CONSTRAINT CK_InventoryCompensation_Kind CHECK (Kind IN (1, 2) AND (Kind = 2 OR ConfusableGroupId IS NOT NULL)),
    CONSTRAINT CK_InventoryCompensation_Qty CHECK (Qty > 0),
    CONSTRAINT CK_InventoryCompensation_Pair CHECK (MinusDifferenceId <> PlusDifferenceId)
);
CREATE INDEX IX_InventoryCompensation_Count ON inv.InventoryCompensation (InventoryCountId);
CREATE INDEX IX_InventoryCompensation_Minus ON inv.InventoryCompensation (MinusDifferenceId);
CREATE INDEX IX_InventoryCompensation_Plus ON inv.InventoryCompensation (PlusDifferenceId);
CREATE INDEX IX_InventoryCompensation_Group ON inv.InventoryCompensation (ConfusableGroupId) WHERE ConfusableGroupId IS NOT NULL;
GO

-- Imputarile (S6 3.7): partea imputabila a unui minus sau diferenta de valoare a unei compensari, impartita pe persoane (angajati sau
-- parteneri, de exemplu transportatorul) in procente care fac 100.
CREATE TABLE inv.InventoryImputation (
    Id                      int IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventoryImputation PRIMARY KEY,
    InventoryCountId        bigint        NOT NULL CONSTRAINT FK_InventoryImputation_Count REFERENCES inv.InventoryCount (Id),
    InventoryDifferenceId   bigint        NULL CONSTRAINT FK_InventoryImputation_Difference REFERENCES inv.InventoryDifference (Id),
    InventoryCompensationId int           NULL CONSTRAINT FK_InventoryImputation_Compensation REFERENCES inv.InventoryCompensation (Id) ON DELETE CASCADE,
    EmployeeId              int           NULL CONSTRAINT FK_InventoryImputation_Employee REFERENCES core.Employee (Id),
    PartnerId               int           NULL CONSTRAINT FK_InventoryImputation_Partner REFERENCES core.Partner (Id),
    SharePct                decimal(5,2)  NOT NULL,
    CreatedAt               datetime2(3)  NOT NULL CONSTRAINT DF_InventoryImputation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy               int           NOT NULL,
    CONSTRAINT CK_InventoryImputation_Source CHECK ((InventoryDifferenceId IS NULL AND InventoryCompensationId IS NOT NULL)
        OR (InventoryDifferenceId IS NOT NULL AND InventoryCompensationId IS NULL)),
    CONSTRAINT CK_InventoryImputation_Person CHECK ((EmployeeId IS NULL AND PartnerId IS NOT NULL) OR (EmployeeId IS NOT NULL AND PartnerId IS NULL)),
    CONSTRAINT CK_InventoryImputation_Share CHECK (SharePct > 0 AND SharePct <= 100)
);
CREATE INDEX IX_InventoryImputation_Count ON inv.InventoryImputation (InventoryCountId);
CREATE INDEX IX_InventoryImputation_Difference ON inv.InventoryImputation (InventoryDifferenceId) WHERE InventoryDifferenceId IS NOT NULL;
CREATE INDEX IX_InventoryImputation_Compensation ON inv.InventoryImputation (InventoryCompensationId) WHERE InventoryCompensationId IS NOT NULL;
CREATE INDEX IX_InventoryImputation_Employee ON inv.InventoryImputation (EmployeeId) WHERE EmployeeId IS NOT NULL;
CREATE INDEX IX_InventoryImputation_Partner ON inv.InventoryImputation (PartnerId) WHERE PartnerId IS NOT NULL;
GO

ALTER TABLE inv.InventoryDifference ADD CONSTRAINT FK_InventoryDifference_ShrinkageNorm FOREIGN KEY (ShrinkageNormId) REFERENCES inv.ShrinkageNorm (Id);
CREATE INDEX IX_InventoryDifference_ShrinkageNormId ON inv.InventoryDifference (ShrinkageNormId) WHERE ShrinkageNormId IS NOT NULL;
GO

CREATE TYPE inv.tt_Imputation AS TABLE (
    RowNo      int          NOT NULL PRIMARY KEY,
    EmployeeId int          NULL,
    PartnerId  int          NULL,
    SharePct   decimal(5,2) NOT NULL
);
GO
