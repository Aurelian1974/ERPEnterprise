-- Stocuri S7.3 (02.05, S7 3.4, 3.5; 7): vechimea stocului si propunerea de depreciere. Intervalele de vechime pe firma (fara randuri = implicit
-- 0–90, 91–180, 181–365, peste 365 de zile cu 0%, 0%, 20%, 50%), zilele fara iesire (NoMovementDays), propunerea de depreciere pe gestiune
-- (ciorna → aprobata sau anulata) cu liniile ei; aprobarea publica PropunereDepreciere catre C2, Stocurile nu fac nota.

ALTER TABLE inv.StockSettings ADD NoMovementDays smallint NOT NULL CONSTRAINT DF_StockSettings_NoMovementDays DEFAULT (180)
    CONSTRAINT CK_StockSettings_NoMovementDays CHECK (NoMovementDays BETWEEN 1 AND 3650);
GO

CREATE TABLE inv.AgingBucket (
    Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AgingBucket PRIMARY KEY,
    CompanyId       int            NOT NULL CONSTRAINT FK_AgingBucket_Company REFERENCES core.Company (Id),
    FromDays        smallint       NOT NULL,      -- intervalul tine pana la FromDays-ul urmator − 1; ultimul e deschis
    DepreciationPct decimal(5,2)   NOT NULL CONSTRAINT DF_AgingBucket_Pct DEFAULT (0),
    CreatedAt       datetime2(3)   NOT NULL CONSTRAINT DF_AgingBucket_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy       int            NOT NULL,
    ModifiedAt      datetime2(3)   NULL,
    ModifiedBy      int            NULL,
    RowVersion      rowversion     NOT NULL,
    CONSTRAINT CK_AgingBucket_FromDays CHECK (FromDays >= 0),
    CONSTRAINT CK_AgingBucket_Pct CHECK (DepreciationPct BETWEEN 0 AND 100)
);
CREATE UNIQUE INDEX UX_AgingBucket_Company_FromDays ON inv.AgingBucket (CompanyId, FromDays);
GO

CREATE TYPE inv.tt_AgingBucket AS TABLE (
    FromDays        smallint      NOT NULL PRIMARY KEY,
    DepreciationPct decimal(5,2)  NOT NULL
);
GO

CREATE TABLE inv.DepreciationProposal (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DepreciationProposal PRIMARY KEY,
    CompanyId         int            NOT NULL CONSTRAINT FK_DepreciationProposal_Company REFERENCES core.Company (Id),
    Number            AS CONCAT('PD-', RIGHT(CONCAT('000000', Id), 6)) PERSISTED,
    WarehouseId       int            NOT NULL CONSTRAINT FK_DepreciationProposal_Warehouse REFERENCES inv.Warehouse (Id),
    AtDate            date           NOT NULL,
    Status            tinyint        NOT NULL CONSTRAINT DF_DepreciationProposal_Status DEFAULT (1),   -- 1 ciorna, 2 aprobata, 3 anulata
    TotalValue        decimal(19,2)  NOT NULL,
    TotalDepreciation decimal(19,2)  NOT NULL,
    DecidedAt         datetime2(3)   NULL,
    DecidedBy         int            NULL,
    CreatedAt         datetime2(3)   NOT NULL CONSTRAINT DF_DepreciationProposal_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int            NOT NULL,
    ModifiedAt        datetime2(3)   NULL,
    ModifiedBy        int            NULL,
    RowVersion        rowversion     NOT NULL,
    CONSTRAINT CK_DepreciationProposal_Status CHECK (Status BETWEEN 1 AND 3),
    CONSTRAINT CK_DepreciationProposal_Decided CHECK (Status = 1 OR (DecidedAt IS NOT NULL AND DecidedBy IS NOT NULL))
);
CREATE INDEX IX_DepreciationProposal_Company_Status ON inv.DepreciationProposal (CompanyId, Status);
CREATE UNIQUE INDEX UX_DepreciationProposal_Draft ON inv.DepreciationProposal (WarehouseId) WHERE Status = 1;
GO

CREATE TABLE inv.DepreciationProposalLine (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DepreciationProposalLine PRIMARY KEY,
    DepreciationProposalId int            NOT NULL CONSTRAINT FK_DepreciationProposalLine_Proposal REFERENCES inv.DepreciationProposal (Id) ON DELETE CASCADE,
    ItemVariantId          int            NOT NULL CONSTRAINT FK_DepreciationProposalLine_ItemVariant REFERENCES core.ItemVariant (Id),
    LotId                  int            NULL CONSTRAINT FK_DepreciationProposalLine_Lot REFERENCES inv.Lot (Id),
    FromDays               smallint       NOT NULL,
    Qty                    decimal(19,6)  NOT NULL,
    Value                  decimal(19,2)  NOT NULL,
    DepreciationPct        decimal(5,2)   NOT NULL,
    Amount                 decimal(19,2)  NOT NULL,
    Reason                 nvarchar(200)  NOT NULL,
    CONSTRAINT CK_DepreciationProposalLine_Values CHECK (Qty > 0 AND Value >= 0 AND DepreciationPct > 0 AND DepreciationPct <= 100 AND Amount >= 0)
);
CREATE INDEX IX_DepreciationProposalLine_Proposal ON inv.DepreciationProposalLine (DepreciationProposalId);
CREATE INDEX IX_DepreciationProposalLine_ItemVariantId ON inv.DepreciationProposalLine (ItemVariantId);
GO

CREATE TYPE inv.tt_DepreciationProposalLine AS TABLE (
    RowNo         int            NOT NULL PRIMARY KEY,
    ItemVariantId int            NOT NULL,
    LotId         int            NULL,
    FromDays      smallint       NOT NULL,
    Qty           decimal(19,6)  NOT NULL,
    Value         decimal(19,2)  NOT NULL,
    DepreciationPct decimal(5,2) NOT NULL,
    Amount        decimal(19,2)  NOT NULL,
    Reason        nvarchar(200)  NOT NULL
);
GO
