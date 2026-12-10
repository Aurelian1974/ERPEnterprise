-- 02.15 M4 Operatiile, pasul M4.8: compunerea si descompunerea (M4 3.4). Documentul fa.AssetRestructure (CDM-CMP compunerea, CDM-DSC
-- descompunerea), sursele si tintele; sumele mutate pe regim le calculeaza C# (rotunjirea firmei, diferenta pe ultima tinta) si vin la validare ca TVP.

-- Compunerea si descompunerea (CDM). Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat.
CREATE TABLE fa.AssetRestructure (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetRestructure PRIMARY KEY,
    CompanyId          int               NOT NULL CONSTRAINT FK_AssetRestructure_Company REFERENCES core.Company(Id),
    TransactionTypeId  int               NOT NULL CONSTRAINT FK_AssetRestructure_TransactionType REFERENCES core.TransactionType(Id),
    RestructureKind    varchar(5)        NOT NULL CONSTRAINT CK_AssetRestructure_Kind CHECK (RestructureKind IN ('MERGE', 'SPLIT')),
    Number             nvarchar(30)      NULL,
    NumberKey          AS UPPER(Number) PERSISTED,
    DocumentDate       date              NOT NULL,
    EffectiveMonth     date              NOT NULL CONSTRAINT CK_AssetRestructure_Month CHECK (DAY(EffectiveMonth) = 1),
    Status             tinyint           NOT NULL CONSTRAINT DF_AssetRestructure_Status DEFAULT (1)
                                         CONSTRAINT CK_AssetRestructure_Status CHECK (Status IN (1, 3, 8, 9)),
    Notes              nvarchar(1000)    NULL,
    ValidatedAt        datetime2(3)      NULL,
    ValidatedBy        int               NULL,
    ReversalDate       date              NULL,
    ReversalReason     nvarchar(500)     NULL,
    ReversedAt         datetime2(3)      NULL,
    ReversedBy         int               NULL,
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_AssetRestructure_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy          int               NOT NULL,
    ModifiedAt         datetime2(3)      NULL,
    ModifiedBy         int               NULL,
    RowVersion         rowversion        NOT NULL,
    CONSTRAINT CK_AssetRestructure_Number CHECK (Status IN (1, 9) OR Number IS NOT NULL),
    CONSTRAINT CK_AssetRestructure_Reversal CHECK (Status <> 8 OR ReversalDate IS NOT NULL)
);
CREATE UNIQUE INDEX UX_AssetRestructure_Company_Number ON fa.AssetRestructure (CompanyId, NumberKey) WHERE Number IS NOT NULL;
CREATE INDEX IX_AssetRestructure_Company_Date ON fa.AssetRestructure (CompanyId, DocumentDate);
CREATE INDEX IX_AssetRestructure_TransactionType ON fa.AssetRestructure (TransactionTypeId);
GO

-- O fisa sursa: la compunere se inchide (starea 7), la descompunere ramane cu o parte sau se inchide. PriorAssetStatus: starea de dinaintea validarii.
CREATE TABLE fa.AssetRestructureSource (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetRestructureSource PRIMARY KEY,
    AssetRestructureId  bigint            NOT NULL CONSTRAINT FK_AssetRestructureSource_Restructure REFERENCES fa.AssetRestructure(Id),
    LineNumber          smallint          NOT NULL,
    AssetId             bigint            NOT NULL CONSTRAINT FK_AssetRestructureSource_Asset REFERENCES fa.Asset(Id),
    PriorAssetStatus    tinyint           NULL
);
CREATE UNIQUE INDEX UX_AssetRestructureSource_Doc_LineNumber ON fa.AssetRestructureSource (AssetRestructureId, LineNumber);
CREATE UNIQUE INDEX UX_AssetRestructureSource_Doc_Asset ON fa.AssetRestructureSource (AssetRestructureId, AssetId);
CREATE INDEX IX_AssetRestructureSource_Asset ON fa.AssetRestructureSource (AssetId);
GO

-- O tinta: fisa noua (AssetId completat la validare) sau, la descompunere, sursa care pastreaza o parte (KeepsSource = 1). Procentul sau valoarea
-- bruta explicita (descompunerea); numele, locul si durata ramasa ale fisei noi (implicit ale sursei).
CREATE TABLE fa.AssetRestructureTarget (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetRestructureTarget PRIMARY KEY,
    AssetRestructureId     bigint            NOT NULL CONSTRAINT FK_AssetRestructureTarget_Restructure REFERENCES fa.AssetRestructure(Id),
    LineNumber             smallint          NOT NULL,
    KeepsSource            bit               NOT NULL CONSTRAINT DF_AssetRestructureTarget_KeepsSource DEFAULT (0),
    AssetId                bigint            NULL CONSTRAINT FK_AssetRestructureTarget_Asset REFERENCES fa.Asset(Id),
    Name                   nvarchar(200)     NULL,
    SharePercent           decimal(9,6)      NULL CONSTRAINT CK_AssetRestructureTarget_Share CHECK (SharePercent > 0 AND SharePercent < 100),
    GrossAmount            decimal(19,4)     NULL CONSTRAINT CK_AssetRestructureTarget_Gross CHECK (GrossAmount > 0),
    LocationId             int               NULL CONSTRAINT FK_AssetRestructureTarget_Location REFERENCES core.Location(Id),
    ResponsibleEmployeeId  int               NULL CONSTRAINT FK_AssetRestructureTarget_Employee REFERENCES core.Employee(Id),
    CostCenterId           int               NULL CONSTRAINT FK_AssetRestructureTarget_CostCenter REFERENCES core.DimensionValue(Id),
    RemainingLifeMonths    smallint          NULL CONSTRAINT CK_AssetRestructureTarget_Life CHECK (RemainingLifeMonths BETWEEN 1 AND 1200)
);
CREATE UNIQUE INDEX UX_AssetRestructureTarget_Doc_LineNumber ON fa.AssetRestructureTarget (AssetRestructureId, LineNumber);
CREATE INDEX IX_AssetRestructureTarget_Asset ON fa.AssetRestructureTarget (AssetId) WHERE AssetId IS NOT NULL;
CREATE INDEX IX_AssetRestructureTarget_Location ON fa.AssetRestructureTarget (LocationId) WHERE LocationId IS NOT NULL;
CREATE INDEX IX_AssetRestructureTarget_Employee ON fa.AssetRestructureTarget (ResponsibleEmployeeId) WHERE ResponsibleEmployeeId IS NOT NULL;
CREATE INDEX IX_AssetRestructureTarget_CostCenter ON fa.AssetRestructureTarget (CostCenterId) WHERE CostCenterId IS NOT NULL;
GO

CREATE TYPE fa.AssetRestructureTargetList AS TABLE (
    LineNumber             smallint        NOT NULL PRIMARY KEY,
    KeepsSource            bit             NOT NULL,
    Name                   nvarchar(200)   NULL,
    SharePercent           decimal(9,6)    NULL,
    GrossAmount            decimal(19,4)   NULL,
    LocationId             int             NULL,
    ResponsibleEmployeeId  int             NULL,
    CostCenterId           int             NULL,
    RemainingLifeMonths    smallint        NULL
);
GO

-- Sumele mutate la validare (calculate in C#): de pe sursa pe tinta (linia tintei), pe fiecare regim.
CREATE TYPE fa.AssetRestructureMoveList AS TABLE (
    TargetLineNumber   smallint        NOT NULL,
    SourceAssetId      bigint          NOT NULL,
    BookCode           varchar(4)      NOT NULL,
    GrossDelta         decimal(19,4)   NOT NULL,
    DepreciationDelta  decimal(19,4)   NOT NULL,
    ImpairmentDelta    decimal(19,4)   NOT NULL,
    ReserveDelta       decimal(19,4)   NOT NULL,
    PRIMARY KEY (TargetLineNumber, SourceAssetId, BookCode)
);
GO
