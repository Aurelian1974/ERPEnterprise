-- Stocuri S6.1 (02.05, S6 2, 3.1–3.4, 7): inventarul (antetul, perimetrul, comisia), instantaneul scripticului, listele si liniile de numarare,
-- renumararile cerute de comisie si diferentele; setarile de numarare ale firmei si suprascrierea modului de blocare pe gestiune.
-- Abatere declarata de la SQL-11 pentru InventorySnapshot si InventoryCountLine (fara RowVersion): doar de adaugare (o renumarare e o runda noua).

ALTER TABLE inv.StockSettings ADD
    CountBlind             bit           NOT NULL CONSTRAINT DF_StockSettings_CountBlind DEFAULT (1),
    CountRecountPct        decimal(5,2)  NOT NULL CONSTRAINT DF_StockSettings_CountRecountPct DEFAULT (2),
    CountRecountValue      decimal(19,2) NOT NULL CONSTRAINT DF_StockSettings_CountRecountValue DEFAULT (500),
    CountApprovalThreshold decimal(19,2) NULL CONSTRAINT DF_StockSettings_CountApprovalThreshold DEFAULT (5000);
GO

ALTER TABLE inv.Warehouse ADD CountFreezeMode tinyint NULL;
GO
ALTER TABLE inv.Warehouse ADD CONSTRAINT CK_Warehouse_CountFreezeMode CHECK (CountFreezeMode IS NULL OR CountFreezeMode IN (1, 2, 3));
GO

CREATE TABLE inv.InventoryCount (
    Id                   bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventoryCount PRIMARY KEY,
    Uid                  uniqueidentifier NOT NULL CONSTRAINT DF_InventoryCount_Uid DEFAULT (NEWID()),
    CompanyId            int            NOT NULL CONSTRAINT FK_InventoryCount_Company REFERENCES core.Company (Id),
    WarehouseId          int            NOT NULL CONSTRAINT FK_InventoryCount_Warehouse REFERENCES inv.Warehouse (Id),
    DepotId              int            NULL CONSTRAINT FK_InventoryCount_Depot REFERENCES inv.Depot (Id),
    Number               nvarchar(40)   NOT NULL,
    CountType            tinyint        NOT NULL,      -- 1 anual, 2 periodic/rotativ, 3 predare, 4 inopinat, 5 eveniment
    ScopeKind            tinyint        NOT NULL,      -- 1 toata gestiunea, 2 selectie
    ReferenceAt          datetime2(0)   NULL,          -- momentul instantaneului si al blocarii (la pornire)
    FreezeMode           tinyint        NOT NULL,      -- 1 gestiunea, 2 articolele din perimetru, 3 fara blocare
    IsBlind              bit            NOT NULL,
    DecisionNo           nvarchar(40)   NULL,
    DecisionDate         date           NULL,
    DecisionFileId       int            NULL,
    HandoverId           int            NULL CONSTRAINT FK_InventoryCount_Handover REFERENCES inv.WarehouseHandover (Id),
    PreviousCountId      bigint         NULL CONSTRAINT FK_InventoryCount_Previous REFERENCES inv.InventoryCount (Id),
    DifferenceDocumentId int            NULL,
    Status               tinyint        NOT NULL CONSTRAINT DF_InventoryCount_Status DEFAULT (1),   -- 1 ciorna ... 6 anulat
    StartedAt            datetime2(3)   NULL,
    CountingClosedAt     datetime2(3)   NULL,
    StartDeclaration     nvarchar(1000) NULL,
    Notes                nvarchar(1000) NULL,
    CreatedAt            datetime2(3)   NOT NULL CONSTRAINT DF_InventoryCount_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy            int            NOT NULL,
    ModifiedAt           datetime2(3)   NULL,
    ModifiedBy           int            NULL,
    RowVersion           rowversion     NOT NULL,
    CONSTRAINT CK_InventoryCount_Type CHECK (CountType BETWEEN 1 AND 5),
    CONSTRAINT CK_InventoryCount_ScopeKind CHECK (ScopeKind IN (1, 2) AND (ScopeKind = 1 OR CountType NOT IN (1, 3))),
    CONSTRAINT CK_InventoryCount_FreezeMode CHECK (FreezeMode IN (1, 2, 3)),
    CONSTRAINT CK_InventoryCount_Status CHECK (Status BETWEEN 1 AND 6)
);
CREATE UNIQUE INDEX UX_InventoryCount_Number ON inv.InventoryCount (CompanyId, WarehouseId, Number);
CREATE UNIQUE INDEX UX_InventoryCount_Uid ON inv.InventoryCount (Uid);
CREATE INDEX IX_InventoryCount_Warehouse_Open ON inv.InventoryCount (WarehouseId, Status) WHERE Status IN (1, 2, 3, 4);
CREATE INDEX IX_InventoryCount_HandoverId ON inv.InventoryCount (HandoverId) WHERE HandoverId IS NOT NULL;
CREATE INDEX IX_InventoryCount_PreviousCountId ON inv.InventoryCount (PreviousCountId) WHERE PreviousCountId IS NOT NULL;
GO

CREATE TABLE inv.InventoryCountScope (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventoryCountScope PRIMARY KEY,
    InventoryCountId bigint         NOT NULL CONSTRAINT FK_InventoryCountScope_Count REFERENCES inv.InventoryCount (Id) ON DELETE CASCADE,
    ItemGroupId      int            NULL CONSTRAINT FK_InventoryCountScope_ItemGroup REFERENCES core.ItemGroup (Id),
    ItemVariantId    int            NULL CONSTRAINT FK_InventoryCountScope_ItemVariant REFERENCES core.ItemVariant (Id),
    BinPrefix        nvarchar(40)   NULL,
    CONSTRAINT CK_InventoryCountScope_One CHECK ((CASE WHEN ItemGroupId IS NULL THEN 0 ELSE 1 END) + (CASE WHEN ItemVariantId IS NULL THEN 0 ELSE 1 END)
        + (CASE WHEN BinPrefix IS NULL THEN 0 ELSE 1 END) = 1)
);
CREATE INDEX IX_InventoryCountScope_Count ON inv.InventoryCountScope (InventoryCountId);
CREATE INDEX IX_InventoryCountScope_ItemVariantId ON inv.InventoryCountScope (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_InventoryCountScope_ItemGroupId ON inv.InventoryCountScope (ItemGroupId) WHERE ItemGroupId IS NOT NULL;
GO

CREATE TABLE inv.InventoryCommissionMember (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventoryCommissionMember PRIMARY KEY,
    InventoryCountId bigint         NOT NULL CONSTRAINT FK_InventoryCommissionMember_Count REFERENCES inv.InventoryCount (Id) ON DELETE CASCADE,
    EmployeeId       int            NOT NULL CONSTRAINT FK_InventoryCommissionMember_Employee REFERENCES core.Employee (Id),
    Role             tinyint        NOT NULL,      -- 1 presedinte, 2 membru, 3 asista (gestionarul)
    CONSTRAINT CK_InventoryCommissionMember_Role CHECK (Role IN (1, 2, 3))
);
CREATE UNIQUE INDEX UX_InventoryCommissionMember ON inv.InventoryCommissionMember (InventoryCountId, EmployeeId);
CREATE INDEX IX_InventoryCommissionMember_EmployeeId ON inv.InventoryCommissionMember (EmployeeId);
GO

CREATE TABLE inv.InventorySnapshot (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventorySnapshot PRIMARY KEY,
    InventoryCountId bigint         NOT NULL CONSTRAINT FK_InventorySnapshot_Count REFERENCES inv.InventoryCount (Id),
    ItemVariantId    int            NOT NULL CONSTRAINT FK_InventorySnapshot_ItemVariant REFERENCES core.ItemVariant (Id),
    LotId            int            NULL CONSTRAINT FK_InventorySnapshot_Lot REFERENCES inv.Lot (Id),
    SerialId         int            NULL CONSTRAINT FK_InventorySnapshot_Serial REFERENCES inv.Serial (Id),
    BinCode          nvarchar(40)   NULL,
    LotKey           AS ISNULL(LotId, 0) PERSISTED,
    SerialKey        AS ISNULL(SerialId, 0) PERSISTED,
    BinKey           AS ISNULL(BinCode, N'') PERSISTED,
    InventoryListId  int            NULL,
    BookQty          decimal(19,6)  NOT NULL,
    UnitCost         decimal(19,6)  NOT NULL,
    RetailPrice      decimal(19,6)  NULL,
    CreatedAt        datetime2(3)   NOT NULL CONSTRAINT DF_InventorySnapshot_CreatedAt DEFAULT (sysutcdatetime())
);
CREATE UNIQUE INDEX UX_InventorySnapshot_Key ON inv.InventorySnapshot (InventoryCountId, ItemVariantId, LotKey, SerialKey, BinKey);
CREATE INDEX IX_InventorySnapshot_List ON inv.InventorySnapshot (InventoryListId);
GO

CREATE TABLE inv.InventoryList (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventoryList PRIMARY KEY,
    InventoryCountId bigint         NOT NULL CONSTRAINT FK_InventoryList_Count REFERENCES inv.InventoryCount (Id),
    ListNo           int            NOT NULL,
    Name             nvarchar(200)  NOT NULL,
    ItemGroupId      int            NULL CONSTRAINT FK_InventoryList_ItemGroup REFERENCES core.ItemGroup (Id),
    Team             nvarchar(400)  NULL,
    Status           tinyint        NOT NULL CONSTRAINT DF_InventoryList_Status DEFAULT (1),   -- 1 deschisa, 2 inchisa de echipa
    ClosedAt         datetime2(3)   NULL,
    ClosedBy         int            NULL,
    CreatedAt        datetime2(3)   NOT NULL CONSTRAINT DF_InventoryList_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy        int            NOT NULL,
    ModifiedAt       datetime2(3)   NULL,
    ModifiedBy       int            NULL,
    RowVersion       rowversion     NOT NULL,
    CONSTRAINT CK_InventoryList_Status CHECK (Status IN (1, 2))
);
CREATE UNIQUE INDEX UX_InventoryList_No ON inv.InventoryList (InventoryCountId, ListNo);
CREATE INDEX IX_InventoryList_ItemGroupId ON inv.InventoryList (ItemGroupId) WHERE ItemGroupId IS NOT NULL;
GO
ALTER TABLE inv.InventorySnapshot ADD CONSTRAINT FK_InventorySnapshot_List FOREIGN KEY (InventoryListId) REFERENCES inv.InventoryList (Id);
GO

CREATE TABLE inv.InventoryCountLine (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventoryCountLine PRIMARY KEY,
    InventoryCountId bigint         NOT NULL CONSTRAINT FK_InventoryCountLine_Count REFERENCES inv.InventoryCount (Id),
    InventoryListId  int            NOT NULL CONSTRAINT FK_InventoryCountLine_List REFERENCES inv.InventoryList (Id),
    ClientLineId     nvarchar(64)   NOT NULL,
    Round            tinyint        NOT NULL,
    ItemVariantId    int            NOT NULL CONSTRAINT FK_InventoryCountLine_ItemVariant REFERENCES core.ItemVariant (Id),
    LotId            int            NULL CONSTRAINT FK_InventoryCountLine_Lot REFERENCES inv.Lot (Id),
    NewLotCode       nvarchar(40)   NULL,          -- lot negasit in evidenta (sau cu alt termen, confirmat): se creeaza la finalizare
    NewExpiryDate    date           NULL,
    SerialId         int            NULL CONSTRAINT FK_InventoryCountLine_Serial REFERENCES inv.Serial (Id),
    BinCode          nvarchar(40)   NULL,
    LotKey           AS ISNULL(LotId, 0) PERSISTED,
    SerialKey        AS ISNULL(SerialId, 0) PERSISTED,
    BinKey           AS ISNULL(BinCode, N'') PERSISTED,
    NewLotKey        AS ISNULL(NewLotCode, N'') + N'|' + ISNULL(CONVERT(nchar(8), NewExpiryDate, 112), N'') PERSISTED,
    UomId            int            NULL CONSTRAINT FK_InventoryCountLine_Uom REFERENCES core.UnitOfMeasure (Id),
    Qty              decimal(19,6)  NOT NULL,
    UomFactor        decimal(19,6)  NOT NULL,
    QtyBase          decimal(19,6)  NOT NULL,
    IsZeroConfirmed  bit            NOT NULL CONSTRAINT DF_InventoryCountLine_Zero DEFAULT (0),
    IsForeignSerial  bit            NOT NULL CONSTRAINT DF_InventoryCountLine_Foreign DEFAULT (0),
    ForeignWarehouseId int          NULL CONSTRAINT FK_InventoryCountLine_ForeignWarehouse REFERENCES inv.Warehouse (Id),
    CountedAt        datetime2(3)   NOT NULL CONSTRAINT DF_InventoryCountLine_CountedAt DEFAULT (sysutcdatetime()),
    CountedBy        int            NOT NULL,
    CONSTRAINT CK_InventoryCountLine_Round CHECK (Round BETWEEN 1 AND 3),
    CONSTRAINT CK_InventoryCountLine_Qty CHECK (Qty >= 0 AND UomFactor > 0 AND QtyBase >= 0 AND (IsZeroConfirmed = 0 OR Qty = 0)),
    CONSTRAINT CK_InventoryCountLine_Serial CHECK (SerialId IS NULL OR QtyBase IN (0, 1))
);
CREATE UNIQUE INDEX UX_InventoryCountLine_Client ON inv.InventoryCountLine (InventoryListId, ClientLineId);
CREATE INDEX IX_InventoryCountLine_Key ON inv.InventoryCountLine (InventoryCountId, ItemVariantId, LotKey, SerialKey, Round) INCLUDE (QtyBase, NewLotKey, BinKey);
CREATE UNIQUE INDEX UX_InventoryCountLine_Serial ON inv.InventoryCountLine (InventoryCountId, SerialId, Round) WHERE SerialId IS NOT NULL AND QtyBase > 0;
CREATE INDEX IX_InventoryCountLine_LotId ON inv.InventoryCountLine (LotId) WHERE LotId IS NOT NULL;
GO

CREATE TABLE inv.InventoryRecountRequest (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventoryRecountRequest PRIMARY KEY,
    InventoryCountId bigint         NOT NULL CONSTRAINT FK_InventoryRecountRequest_Count REFERENCES inv.InventoryCount (Id),
    ItemVariantId    int            NOT NULL CONSTRAINT FK_InventoryRecountRequest_ItemVariant REFERENCES core.ItemVariant (Id),
    LotKey           int            NOT NULL,
    SerialKey        int            NOT NULL,
    BinKey           nvarchar(40)   NOT NULL,
    Round            tinyint        NOT NULL,
    Reason           nvarchar(400)  NULL,
    CreatedAt        datetime2(3)   NOT NULL CONSTRAINT DF_InventoryRecountRequest_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy        int            NOT NULL,
    CONSTRAINT CK_InventoryRecountRequest_Round CHECK (Round IN (2, 3))
);
CREATE UNIQUE INDEX UX_InventoryRecountRequest ON inv.InventoryRecountRequest (InventoryCountId, ItemVariantId, LotKey, SerialKey, BinKey, Round);
GO

CREATE TABLE inv.InventoryDifference (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventoryDifference PRIMARY KEY,
    InventoryCountId       bigint         NOT NULL CONSTRAINT FK_InventoryDifference_Count REFERENCES inv.InventoryCount (Id),
    ItemVariantId          int            NOT NULL CONSTRAINT FK_InventoryDifference_ItemVariant REFERENCES core.ItemVariant (Id),
    LotId                  int            NULL CONSTRAINT FK_InventoryDifference_Lot REFERENCES inv.Lot (Id),
    SerialId               int            NULL CONSTRAINT FK_InventoryDifference_Serial REFERENCES inv.Serial (Id),
    BinCode                nvarchar(40)   NULL,
    NewLotCode             nvarchar(40)   NULL,
    NewExpiryDate          date           NULL,
    LotKey                 AS ISNULL(LotId, 0) PERSISTED,
    SerialKey              AS ISNULL(SerialId, 0) PERSISTED,
    BinKey                 AS ISNULL(BinCode, N'') PERSISTED,
    NewLotKey              AS ISNULL(NewLotCode, N'') + N'|' + ISNULL(CONVERT(nchar(8), NewExpiryDate, 112), N'') PERSISTED,
    BookQty                decimal(19,6)  NOT NULL,
    CountedQty             decimal(19,6)  NOT NULL,
    DiffQty                AS (CountedQty - BookQty) PERSISTED,
    UnitCost               decimal(19,6)  NOT NULL,
    SalePrice              decimal(19,4)  NULL,
    DiffValue              decimal(19,2)  NOT NULL,
    IsForeignSerial        bit            NOT NULL CONSTRAINT DF_InventoryDifference_Foreign DEFAULT (0),
    ShrinkageQty           decimal(19,6)  NOT NULL CONSTRAINT DF_InventoryDifference_Shrinkage DEFAULT (0),
    CompensatedQty         decimal(19,6)  NOT NULL CONSTRAINT DF_InventoryDifference_Compensated DEFAULT (0),
    LotCorrectionQty       decimal(19,6)  NOT NULL CONSTRAINT DF_InventoryDifference_LotCorrection DEFAULT (0),
    ChargeableQty          decimal(19,6)  NOT NULL CONSTRAINT DF_InventoryDifference_Chargeable DEFAULT (0),
    NonChargeableQty       decimal(19,6)  NOT NULL CONSTRAINT DF_InventoryDifference_NonChargeable DEFAULT (0),
    NonChargeableReason    nvarchar(400)  NULL,
    IsDepreciationProposal bit            NOT NULL CONSTRAINT DF_InventoryDifference_Depr DEFAULT (0),
    MovementId             bigint         NULL CONSTRAINT FK_InventoryDifference_Movement REFERENCES inv.StockMovement (Id),
    CreatedAt              datetime2(3)   NOT NULL CONSTRAINT DF_InventoryDifference_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy              int            NOT NULL,
    ModifiedAt             datetime2(3)   NULL,
    ModifiedBy             int            NULL,
    RowVersion             rowversion     NOT NULL,
    CONSTRAINT CK_InventoryDifference_Qty CHECK (CountedQty >= 0),
    CONSTRAINT CK_InventoryDifference_Parts CHECK (ShrinkageQty >= 0 AND CompensatedQty >= 0 AND LotCorrectionQty >= 0
        AND ChargeableQty >= 0 AND NonChargeableQty >= 0),
    CONSTRAINT CK_InventoryDifference_Serial CHECK (SerialId IS NULL OR (BookQty IN (0, 1) AND CountedQty IN (0, 1)))
);
CREATE UNIQUE INDEX UX_InventoryDifference_Key ON inv.InventoryDifference (InventoryCountId, ItemVariantId, LotKey, SerialKey, BinKey, NewLotKey);
CREATE INDEX IX_InventoryDifference_Count ON inv.InventoryDifference (InventoryCountId) INCLUDE (DiffQty, DiffValue);
CREATE INDEX IX_InventoryDifference_MovementId ON inv.InventoryDifference (MovementId) WHERE MovementId IS NOT NULL;
GO

-- Perimetrul unui inventar (variante si grupe), ca TVP (SP-07).
CREATE TYPE inv.tt_InventoryScope AS TABLE (
    RowNo         int           NOT NULL PRIMARY KEY,
    ItemGroupId   int           NULL,
    ItemVariantId int           NULL,
    BinPrefix     nvarchar(40)  NULL
);
GO

-- Comisia de inventariere, ca TVP.
CREATE TYPE inv.tt_CommissionMember AS TABLE (
    EmployeeId int     NOT NULL PRIMARY KEY,
    Role       tinyint NOT NULL
);
GO
