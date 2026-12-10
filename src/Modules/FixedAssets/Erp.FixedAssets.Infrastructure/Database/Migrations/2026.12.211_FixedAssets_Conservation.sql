-- 02.15 M4 Operatiile, pasul M4.7: conservarea (M4 3.3). Documentul fa.AssetConservation (CNS-PUN punerea, CNS-REP repunerea, generata din punerea
-- validata) cu liniile pe fisa; luna de la care regimul e suspendat pe fa.AssetBook (amortizarea lunii documentului se calculeaza inca).

-- Prima luna fara amortizare a regimului suspendat; NULL cand regimul nu e suspendat.
ALTER TABLE fa.AssetBook ADD SuspendedFrom date NULL;
GO

-- Conservarea (CNS). Kind: START punerea, END repunerea (din SourceConservationId). Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat.
CREATE TABLE fa.AssetConservation (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetConservation PRIMARY KEY,
    CompanyId             int               NOT NULL CONSTRAINT FK_AssetConservation_Company REFERENCES core.Company(Id),
    TransactionTypeId     int               NOT NULL CONSTRAINT FK_AssetConservation_TransactionType REFERENCES core.TransactionType(Id),
    ConservationKind      varchar(5)        NOT NULL CONSTRAINT CK_AssetConservation_Kind CHECK (ConservationKind IN ('START', 'END')),
    Number                nvarchar(30)      NULL,
    NumberKey             AS UPPER(Number) PERSISTED,
    DocumentDate          date              NOT NULL,
    EffectiveMonth        date              NOT NULL,
    ReasonId              int               NULL CONSTRAINT FK_AssetConservation_Reason REFERENCES fa.AssetReason(Id),
    ExpectedEndDate       date              NULL,
    SourceConservationId  bigint            NULL CONSTRAINT FK_AssetConservation_Source REFERENCES fa.AssetConservation(Id),
    Status                tinyint           NOT NULL CONSTRAINT DF_AssetConservation_Status DEFAULT (1)
                                            CONSTRAINT CK_AssetConservation_Status CHECK (Status IN (1, 3, 8, 9)),
    Notes                 nvarchar(1000)    NULL,
    ValidatedAt           datetime2(3)      NULL,
    ValidatedBy           int               NULL,
    ReversalDate          date              NULL,
    ReversalReason        nvarchar(500)     NULL,
    ReversedAt            datetime2(3)      NULL,
    ReversedBy            int               NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_AssetConservation_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL,
    ModifiedAt            datetime2(3)      NULL,
    ModifiedBy            int               NULL,
    RowVersion            rowversion        NOT NULL,
    CONSTRAINT CK_AssetConservation_Number CHECK (Status IN (1, 9) OR Number IS NOT NULL),
    CONSTRAINT CK_AssetConservation_Reversal CHECK (Status <> 8 OR ReversalDate IS NOT NULL),
    CONSTRAINT CK_AssetConservation_Source CHECK ((ConservationKind = 'END' AND SourceConservationId IS NOT NULL) OR (ConservationKind = 'START' AND SourceConservationId IS NULL)),
    CONSTRAINT CK_AssetConservation_Month CHECK (DAY(EffectiveMonth) = 1)
);
CREATE UNIQUE INDEX UX_AssetConservation_Company_Number ON fa.AssetConservation (CompanyId, NumberKey) WHERE Number IS NOT NULL;
CREATE INDEX IX_AssetConservation_Company_Date ON fa.AssetConservation (CompanyId, DocumentDate);
CREATE INDEX IX_AssetConservation_TransactionType ON fa.AssetConservation (TransactionTypeId);
CREATE INDEX IX_AssetConservation_Reason ON fa.AssetConservation (ReasonId) WHERE ReasonId IS NOT NULL;
CREATE INDEX IX_AssetConservation_Source ON fa.AssetConservation (SourceConservationId) WHERE SourceConservationId IS NOT NULL;
GO

-- O fisa: la validare starea dinainte, regimurile suspendate (masca 1 BOOK, 2 TAX, 4 IFRS) si luna de la care; la repunere lunile suspendate
-- (prelungirea duratei). IsOpen: punerea validata fara repunere (cel mult una pe fisa, 65460).
CREATE TABLE fa.AssetConservationLine (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetConservationLine PRIMARY KEY,
    AssetConservationId   bigint            NOT NULL CONSTRAINT FK_AssetConservationLine_Conservation REFERENCES fa.AssetConservation(Id),
    LineNumber            smallint          NOT NULL,
    AssetId               bigint            NOT NULL CONSTRAINT FK_AssetConservationLine_Asset REFERENCES fa.Asset(Id),
    PriorAssetStatus      tinyint           NULL,
    SuspendedBooks        tinyint           NULL CONSTRAINT CK_AssetConservationLine_Books CHECK (SuspendedBooks BETWEEN 0 AND 7),
    SuspendedFrom         date              NULL,
    SuspendedMonths       smallint          NULL,
    IsOpen                bit               NOT NULL CONSTRAINT DF_AssetConservationLine_IsOpen DEFAULT (0)
);
CREATE UNIQUE INDEX UX_AssetConservationLine_Doc_LineNumber ON fa.AssetConservationLine (AssetConservationId, LineNumber);
CREATE UNIQUE INDEX UX_AssetConservationLine_Doc_Asset ON fa.AssetConservationLine (AssetConservationId, AssetId);
CREATE UNIQUE INDEX UX_AssetConservationLine_Open ON fa.AssetConservationLine (AssetId) WHERE IsOpen = 1;
CREATE INDEX IX_AssetConservationLine_Asset ON fa.AssetConservationLine (AssetId);
GO
