-- Stocuri, S7.2: concordanta stoc–contabilitate (02.05, S7 3.3): rularile (zilnic, la inchiderea lunii, la cerere), liniile pe gestiune cu
-- conturile, valorile, diferenta, cauzele gasite si explicarea diferentei; ora jobului zilnic in setari.

ALTER TABLE inv.StockSettings ADD ReconciliationTime time(0) NOT NULL CONSTRAINT DF_StockSettings_ReconciliationTime DEFAULT ('02:00');
GO

CREATE TABLE inv.ReconciliationRun (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReconciliationRun PRIMARY KEY,
    CompanyId   int            NOT NULL CONSTRAINT FK_ReconciliationRun_Company REFERENCES core.Company (Id),
    AtDate      date           NOT NULL,
    RunKind     tinyint        NOT NULL,      -- 1 jobul zilnic, 2 inchiderea lunii, 3 la cerere
    IsBalanced  bit            NOT NULL,
    StockTotal  decimal(19,2)  NOT NULL,
    LedgerTotal decimal(19,2)  NOT NULL,
    CreatedAt   datetime2(3)   NOT NULL CONSTRAINT DF_ReconciliationRun_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy   int            NOT NULL,
    CONSTRAINT CK_ReconciliationRun_Kind CHECK (RunKind IN (1, 2, 3))
);
CREATE UNIQUE INDEX UX_ReconciliationRun_Key ON inv.ReconciliationRun (CompanyId, AtDate, RunKind);
GO

CREATE TABLE inv.ReconciliationLine (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReconciliationLine PRIMARY KEY,
    ReconciliationRunId int            NOT NULL CONSTRAINT FK_ReconciliationLine_Run REFERENCES inv.ReconciliationRun (Id) ON DELETE CASCADE,
    WarehouseId         int            NOT NULL CONSTRAINT FK_ReconciliationLine_Warehouse REFERENCES inv.Warehouse (Id),
    Accounts            nvarchar(200)  NULL,          -- conturile contabile cu sold ale gestiunii (371, 378, 4428…)
    StockValue          decimal(19,2)  NOT NULL,
    LedgerValue         decimal(19,2)  NOT NULL,
    Difference          AS (LedgerValue - StockValue) PERSISTED,
    Causes              nvarchar(max)  NULL,          -- lista JSON a cauzelor gasite
    IsExplained         bit            NOT NULL CONSTRAINT DF_ReconciliationLine_IsExplained DEFAULT (0),
    ExplanationReason   nvarchar(400)  NULL,
    ExplanationDocument nvarchar(100)  NULL,
    ExplainedAt         datetime2(3)   NULL,
    ExplainedBy         int            NULL,
    RowVersion          rowversion     NOT NULL,
    CONSTRAINT CK_ReconciliationLine_Causes CHECK (Causes IS NULL OR ISJSON(Causes) = 1),
    CONSTRAINT CK_ReconciliationLine_Explained CHECK (IsExplained = 0 OR ExplanationReason IS NOT NULL)
);
CREATE UNIQUE INDEX UX_ReconciliationLine_Warehouse ON inv.ReconciliationLine (ReconciliationRunId, WarehouseId);
CREATE INDEX IX_ReconciliationLine_Explained ON inv.ReconciliationLine (ReconciliationRunId, IsExplained);
CREATE INDEX IX_ReconciliationLine_WarehouseId ON inv.ReconciliationLine (WarehouseId);
GO

CREATE TYPE inv.tt_ReconciliationLine AS TABLE (
    WarehouseId int            NOT NULL PRIMARY KEY,
    Accounts    nvarchar(200)  NULL,
    StockValue  decimal(19,2)  NOT NULL,
    LedgerValue decimal(19,2)  NOT NULL,
    Causes      nvarchar(max)  NULL
);
GO
