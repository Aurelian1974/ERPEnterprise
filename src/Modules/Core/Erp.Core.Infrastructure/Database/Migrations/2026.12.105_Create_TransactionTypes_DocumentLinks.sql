-- Tipuri de tranzactii, legaturi intre documente si istoricul starilor (02.01, 3.6; decizia D1 de la 02.04 Achizitii, 26.11.2026).
-- Comportamentul (Behavior) e definit in codul modulelor; aici stau doar tranzactiile (configurabile), sursele, drepturile pe roluri,
-- legaturile pe linie cu cantitate, inchiderile manuale ale liniilor sursa si istoricul starilor documentelor.
CREATE TABLE core.TransactionType (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TransactionType PRIMARY KEY,
    CompanyId         int               NULL CONSTRAINT FK_TransactionType_Company REFERENCES core.Company (Id),
    CompanyKey        AS ISNULL(CompanyId, 0) PERSISTED,
    Module            varchar(10)       NOT NULL,
    DocumentType      varchar(40)       NOT NULL,
    Behavior          varchar(60)       NOT NULL,
    Code              nvarchar(20)      NOT NULL,
    CodeKey           AS UPPER(Code) PERSISTED,
    Name              nvarchar(150)     NOT NULL,
    Mode              tinyint           NOT NULL CONSTRAINT CK_TransactionType_Mode CHECK (Mode IN (1, 2)),
    ConsumptionGroup  varchar(20)       NULL,
    OverTolerancePct  decimal(9,4)      NOT NULL CONSTRAINT DF_TransactionType_OverTolerancePct DEFAULT (0)
                                                 CONSTRAINT CK_TransactionType_OverTolerancePct CHECK (OverTolerancePct BETWEEN 0 AND 100),
    LimitsConsumption bit               NOT NULL CONSTRAINT DF_TransactionType_LimitsConsumption DEFAULT (1),
    AllowManualLines  bit               NOT NULL CONSTRAINT DF_TransactionType_AllowManualLines DEFAULT (0),
    AllowCostCenter   bit               NOT NULL CONSTRAINT DF_TransactionType_AllowCostCenter DEFAULT (0),
    -- Semnalele pentru contare (C2), ca tablou JSON de coduri (["Import", "X_PROPRIU"]).
    PostingFlags      nvarchar(200)     NULL CONSTRAINT CK_TransactionType_PostingFlags CHECK (PostingFlags IS NULL OR ISJSON(PostingFlags) = 1),
    DefaultsJson      nvarchar(max)     NULL CONSTRAINT CK_TransactionType_DefaultsJson CHECK (DefaultsJson IS NULL OR ISJSON(DefaultsJson) = 1),
    Description       nvarchar(1000)    NULL,
    IsSystem          bit               NOT NULL CONSTRAINT DF_TransactionType_IsSystem DEFAULT (0),
    IsActive          bit               NOT NULL CONSTRAINT DF_TransactionType_IsActive DEFAULT (1),
    SortOrder         int               NOT NULL CONSTRAINT DF_TransactionType_SortOrder DEFAULT (0),
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_TransactionType_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    ModifiedAt        datetime2(3)      NULL,
    ModifiedBy        int               NULL,
    RowVersion        rowversion        NOT NULL,
    -- O tranzactie generata are grup de consum; una manuala nu.
    CONSTRAINT CK_TransactionType_ConsumptionGroup CHECK ((Mode = 1 AND ConsumptionGroup IS NULL) OR (Mode = 2 AND ConsumptionGroup IS NOT NULL))
);
CREATE UNIQUE INDEX UX_TransactionType_CodeKey ON core.TransactionType (CompanyKey, DocumentType, CodeKey);
CREATE INDEX IX_TransactionType_DocumentType ON core.TransactionType (DocumentType, IsActive) INCLUDE (Code, Name, Behavior);
GO

CREATE TABLE core.TransactionTypeSource (
    Id                 int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TransactionTypeSource PRIMARY KEY,
    TransactionTypeId  int               NOT NULL CONSTRAINT FK_TransactionTypeSource_TransactionType REFERENCES core.TransactionType (Id),
    SourceDocumentType varchar(40)       NOT NULL,
    IsPrimary          bit               NOT NULL,
    [Level]            tinyint           NOT NULL CONSTRAINT CK_TransactionTypeSource_Level CHECK ([Level] IN (1, 2)),
    Measure            tinyint           NOT NULL CONSTRAINT CK_TransactionTypeSource_Measure CHECK (Measure IN (1, 2, 3)),
    -- Starile sursei in care poate fi preluata, ca tablou JSON de numere ([2, 3]); gol = orice stare.
    AllowedStatuses    nvarchar(100)     NULL CONSTRAINT CK_TransactionTypeSource_AllowedStatuses CHECK (AllowedStatuses IS NULL OR ISJSON(AllowedStatuses) = 1),
    FilterCode         varchar(40)       NULL,
    IsRequired         bit               NOT NULL CONSTRAINT DF_TransactionTypeSource_IsRequired DEFAULT (0),
    CONSTRAINT UQ_TransactionTypeSource UNIQUE (TransactionTypeId, SourceDocumentType)
);
CREATE UNIQUE INDEX UX_TransactionTypeSource_Primary ON core.TransactionTypeSource (TransactionTypeId) WHERE IsPrimary = 1;
GO

CREATE TABLE core.TransactionTypeRole (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TransactionTypeRole PRIMARY KEY,
    TransactionTypeId int               NOT NULL CONSTRAINT FK_TransactionTypeRole_TransactionType REFERENCES core.TransactionType (Id),
    RoleId            int               NOT NULL CONSTRAINT FK_TransactionTypeRole_Role REFERENCES core.Role (Id),
    IsDefault         bit               NOT NULL CONSTRAINT DF_TransactionTypeRole_IsDefault DEFAULT (0),
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_TransactionTypeRole_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    CONSTRAINT UQ_TransactionTypeRole UNIQUE (TransactionTypeId, RoleId)
);
CREATE INDEX IX_TransactionTypeRole_Role ON core.TransactionTypeRole (RoleId);
GO

-- Un rand pe pereche (linie sursa, linie destinatie); sursele pe antet au liniile goale si folosesc valoarea.
-- State: 1 In ciorna (rezervata, scade din disponibil) · 2 Activa · 0 Inactiva (destinatia anulata sau stornata; nu se sterge).
CREATE TABLE core.DocumentLink (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DocumentLink PRIMARY KEY,
    CompanyId          int               NOT NULL CONSTRAINT FK_DocumentLink_Company REFERENCES core.Company (Id),
    SourceModule       varchar(10)       NOT NULL,
    SourceDocumentType varchar(40)       NOT NULL,
    SourceDocumentId   bigint            NOT NULL,
    SourceLineId       bigint            NULL,
    DestModule         varchar(10)       NOT NULL,
    DestDocumentType   varchar(40)       NOT NULL,
    DestDocumentId     bigint            NOT NULL,
    DestLineId         bigint            NULL,
    TransactionTypeId  int               NOT NULL CONSTRAINT FK_DocumentLink_TransactionType REFERENCES core.TransactionType (Id),
    ConsumptionGroup   varchar(20)       NOT NULL,
    Qty                decimal(19,6)     NULL,
    Amount             decimal(19,4)     NULL,
    AmountRon          decimal(19,4)     NULL,
    State              tinyint           NOT NULL CONSTRAINT CK_DocumentLink_State CHECK (State IN (0, 1, 2)),
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_DocumentLink_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int               NOT NULL,
    DeactivatedAt      datetime2(3)      NULL,
    DeactivatedBy      int               NULL,
    CONSTRAINT CK_DocumentLink_Measure CHECK (Qty IS NOT NULL OR Amount IS NOT NULL OR AmountRon IS NOT NULL)
);
CREATE INDEX IX_DocumentLink_SourceLine ON core.DocumentLink (SourceDocumentType, SourceLineId, ConsumptionGroup) INCLUDE (Qty, Amount, AmountRon, State);
CREATE INDEX IX_DocumentLink_SourceDocument ON core.DocumentLink (SourceDocumentType, SourceDocumentId) INCLUDE (ConsumptionGroup, Qty, Amount, AmountRon, State);
CREATE INDEX IX_DocumentLink_DestDocument ON core.DocumentLink (DestDocumentType, DestDocumentId) INCLUDE (State);
GO

CREATE TABLE core.DocumentLineClosure (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DocumentLineClosure PRIMARY KEY,
    CompanyId          int               NOT NULL CONSTRAINT FK_DocumentLineClosure_Company REFERENCES core.Company (Id),
    SourceModule       varchar(10)       NOT NULL,
    SourceDocumentType varchar(40)       NOT NULL,
    SourceDocumentId   bigint            NOT NULL,
    SourceLineId       bigint            NOT NULL,
    ConsumptionGroup   varchar(20)       NOT NULL,
    ClosedQty          decimal(19,6)     NOT NULL CONSTRAINT CK_DocumentLineClosure_ClosedQty CHECK (ClosedQty > 0),
    Reason             nvarchar(500)     NOT NULL,
    ClosedAt           datetime2(3)      NOT NULL CONSTRAINT DF_DocumentLineClosure_ClosedAt DEFAULT (sysutcdatetime()),
    ClosedBy           int               NOT NULL,
    ReopenedAt         datetime2(3)      NULL,
    ReopenedBy         int               NULL
);
CREATE UNIQUE INDEX UX_DocumentLineClosure_Open ON core.DocumentLineClosure (SourceDocumentType, SourceLineId, ConsumptionGroup)
    INCLUDE (ClosedQty) WHERE ReopenedAt IS NULL;
GO

CREATE TABLE core.DocumentStatusLog (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DocumentStatusLog PRIMARY KEY,
    CompanyId     int                  NOT NULL CONSTRAINT FK_DocumentStatusLog_Company REFERENCES core.Company (Id),
    Module        varchar(10)          NOT NULL,
    DocumentType  varchar(40)          NOT NULL,
    DocumentId    bigint               NOT NULL,
    FromStatus    tinyint              NULL,
    ToStatus      tinyint              NOT NULL,
    Reason        nvarchar(500)        NULL,
    OccurredAt    datetime2(3)         NOT NULL CONSTRAINT DF_DocumentStatusLog_OccurredAt DEFAULT (sysutcdatetime()),
    UserId        int                  NOT NULL,
    CorrelationId uniqueidentifier     NULL
);
CREATE INDEX IX_DocumentStatusLog_Document ON core.DocumentStatusLog (DocumentType, DocumentId, OccurredAt);
GO

-- SP-21: istoricul starilor doar se adauga (ca AuditEntry, 50009).
CREATE TRIGGER core.tr_DocumentStatusLog_Immutable ON core.DocumentStatusLog
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 50009, N'Istoricul stărilor nu poate fi modificat sau șters.', 1;
END;
GO

-- Liniile preluate (consum) sau interogate (disponibil). SourceQty / SourceAmount / SourceAmountRon sunt cantitatea si valorile liniei
-- sursa (sau ale antetului, pentru sursele pe antet), date de modulul sursa (ILinkableDocumentSource); SourceStatus e starea documentului sursa.
-- ConsumptionGroup se completeaza doar la disponibil; la consum vine din tranzactie.
CREATE TYPE core.DocumentLinkLineList AS TABLE (
    SourceModule       varchar(10)   NOT NULL,
    SourceDocumentType varchar(40)   NOT NULL,
    SourceDocumentId   bigint        NOT NULL,
    SourceLineId       bigint        NULL,
    ConsumptionGroup   varchar(20)   NULL,
    SourceStatus       tinyint       NULL,
    SourceQty          decimal(19,6) NULL,
    SourceAmount       decimal(19,4) NULL,
    SourceAmountRon    decimal(19,4) NULL,
    DestLineId         bigint        NULL,
    Qty                decimal(19,6) NULL,
    Amount             decimal(19,4) NULL,
    AmountRon          decimal(19,4) NULL
);
GO

CREATE TYPE core.SourceDocumentList AS TABLE (
    SourceDocumentType varchar(40) NOT NULL,
    SourceDocumentId   bigint      NOT NULL,
    PRIMARY KEY (SourceDocumentType, SourceDocumentId)
);
GO

CREATE TYPE core.BigIdList AS TABLE (
    Id bigint NOT NULL PRIMARY KEY
);
GO
