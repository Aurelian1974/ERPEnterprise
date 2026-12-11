-- 02.15 M5 Iesirile, pasul M5.1: documentul de iesire IMF (fa.AssetDisposal, M5 3.1, 7), liniile pe fisa (o fisa iese o singura data), valorile la
-- iesire pe regim si comisia (casarea, trecerea in obiecte de inventar). Materialele recuperate (M5.2) si imputarile (M5.6) vin cu pasii lor.

-- Iesirea (IMF). DisposalKind dupa comportamentul tranzactiei: SALE, SCRAP, SHORTAGE, DONATION, CONTRIBUTION, GROUP, TO_OB. Documentul sursa: factura
-- (IMF-VZ, IMF-GRP), lista de inventar (IMF-LIP), contractul. Aprobarea (ApprovedAt/ApprovedBy) o da Seful administrativ; salvarea ciornei o anuleaza.
-- Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat.
CREATE TABLE fa.AssetDisposal (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetDisposal PRIMARY KEY,
    CompanyId             int               NOT NULL CONSTRAINT FK_AssetDisposal_Company REFERENCES core.Company(Id),
    TransactionTypeId     int               NOT NULL CONSTRAINT FK_AssetDisposal_TransactionType REFERENCES core.TransactionType(Id),
    DisposalKind          varchar(12)       NOT NULL CONSTRAINT CK_AssetDisposal_Kind
                                            CHECK (DisposalKind IN ('SALE', 'SCRAP', 'SHORTAGE', 'DONATION', 'CONTRIBUTION', 'GROUP', 'TO_OB')),
    Number                nvarchar(30)      NULL,
    NumberKey             AS UPPER(Number) PERSISTED,
    DocumentDate          date              NOT NULL,
    ReasonId              int               NULL CONSTRAINT FK_AssetDisposal_Reason REFERENCES fa.AssetReason(Id),
    PartnerId             int               NULL CONSTRAINT FK_AssetDisposal_Partner REFERENCES core.Partner(Id),
    SourceDocumentType    varchar(40)       NULL,
    SourceDocumentId      bigint            NULL,
    ApprovedAt            datetime2(3)      NULL,
    ApprovedBy            int               NULL,
    Status                tinyint           NOT NULL CONSTRAINT DF_AssetDisposal_Status DEFAULT (1)
                                            CONSTRAINT CK_AssetDisposal_Status CHECK (Status IN (1, 3, 8, 9)),
    Notes                 nvarchar(1000)    NULL,
    ValidatedAt           datetime2(3)      NULL,
    ValidatedBy           int               NULL,
    ReversalDate          date              NULL,
    ReversalReason        nvarchar(500)     NULL,
    ReversedAt            datetime2(3)      NULL,
    ReversedBy            int               NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_AssetDisposal_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL,
    ModifiedAt            datetime2(3)      NULL,
    ModifiedBy            int               NULL,
    RowVersion            rowversion        NOT NULL,
    CONSTRAINT CK_AssetDisposal_Number CHECK (Status IN (1, 9) OR Number IS NOT NULL),
    CONSTRAINT CK_AssetDisposal_Reversal CHECK (Status <> 8 OR ReversalDate IS NOT NULL),
    CONSTRAINT CK_AssetDisposal_Source CHECK ((SourceDocumentType IS NULL AND SourceDocumentId IS NULL)
        OR (SourceDocumentType IS NOT NULL AND SourceDocumentId IS NOT NULL)),
    CONSTRAINT CK_AssetDisposal_Approval CHECK ((ApprovedAt IS NULL AND ApprovedBy IS NULL) OR (ApprovedAt IS NOT NULL AND ApprovedBy IS NOT NULL))
);
CREATE UNIQUE INDEX UX_AssetDisposal_Company_Number ON fa.AssetDisposal (CompanyId, NumberKey) WHERE Number IS NOT NULL;
CREATE INDEX IX_AssetDisposal_Company_Date ON fa.AssetDisposal (CompanyId, DocumentDate);
CREATE INDEX IX_AssetDisposal_TransactionType ON fa.AssetDisposal (TransactionTypeId);
CREATE INDEX IX_AssetDisposal_Reason ON fa.AssetDisposal (ReasonId) WHERE ReasonId IS NOT NULL;
CREATE INDEX IX_AssetDisposal_Partner ON fa.AssetDisposal (PartnerId) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_AssetDisposal_Source ON fa.AssetDisposal (SourceDocumentType, SourceDocumentId) WHERE SourceDocumentId IS NOT NULL;
GO

-- O fisa a iesirii. ParentLineId: linia parintelui pentru componentele adaugate automat (65110). La validare: starea dinainte, grupa si centrul de cost
-- la data iesirii, conservarea inchisa (ConservationLineId). IncomeAmount: venitul (pretul din factura, valoarea de aport), cand exista.
-- IsPosted: iesirea validata si nestornata; o fisa iese o singura data (UX_AssetDisposalLine_Posted).
CREATE TABLE fa.AssetDisposalLine (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetDisposalLine PRIMARY KEY,
    AssetDisposalId       bigint            NOT NULL CONSTRAINT FK_AssetDisposalLine_Disposal REFERENCES fa.AssetDisposal(Id),
    LineNumber            smallint          NOT NULL,
    AssetId               bigint            NOT NULL CONSTRAINT FK_AssetDisposalLine_Asset REFERENCES fa.Asset(Id),
    ParentLineId          bigint            NULL CONSTRAINT FK_AssetDisposalLine_Parent REFERENCES fa.AssetDisposalLine(Id),
    SourceLineId          bigint            NULL,
    IncomeAmount          decimal(19,2)     NULL CONSTRAINT CK_AssetDisposalLine_Income CHECK (IncomeAmount >= 0),
    PriorAssetStatus      tinyint           NULL,
    AssetGroupId          int               NULL CONSTRAINT FK_AssetDisposalLine_Group REFERENCES fa.AssetGroup(Id),
    CostCenterId          int               NULL CONSTRAINT FK_AssetDisposalLine_CostCenter REFERENCES core.DimensionValue(Id),
    ConservationLineId    bigint            NULL CONSTRAINT FK_AssetDisposalLine_Conservation REFERENCES fa.AssetConservationLine(Id),
    IsPosted              bit               NOT NULL CONSTRAINT DF_AssetDisposalLine_IsPosted DEFAULT (0)
);
CREATE UNIQUE INDEX UX_AssetDisposalLine_Doc_LineNumber ON fa.AssetDisposalLine (AssetDisposalId, LineNumber);
CREATE UNIQUE INDEX UX_AssetDisposalLine_Doc_Asset ON fa.AssetDisposalLine (AssetDisposalId, AssetId);
CREATE UNIQUE INDEX UX_AssetDisposalLine_Posted ON fa.AssetDisposalLine (AssetId) WHERE IsPosted = 1;
CREATE INDEX IX_AssetDisposalLine_Asset ON fa.AssetDisposalLine (AssetId);
CREATE INDEX IX_AssetDisposalLine_Parent ON fa.AssetDisposalLine (ParentLineId) WHERE ParentLineId IS NOT NULL;
CREATE INDEX IX_AssetDisposalLine_Group ON fa.AssetDisposalLine (AssetGroupId) WHERE AssetGroupId IS NOT NULL;
CREATE INDEX IX_AssetDisposalLine_CostCenter ON fa.AssetDisposalLine (CostCenterId) WHERE CostCenterId IS NOT NULL;
CREATE INDEX IX_AssetDisposalLine_Conservation ON fa.AssetDisposalLine (ConservationLineId) WHERE ConservationLineId IS NOT NULL;
GO

-- Valorile la iesire pe regim (citite din jurnal la validare, nu editate): brutul, amortizarea cumulata (cu cota lunii iesirii), din care cota scrisa de
-- iesire (ExitDepreciation, ExitMonths), deprecierea, rezerva din reevaluare transferata; valoarea neta = brut - amortizare - depreciere.
CREATE TABLE fa.AssetDisposalLineBook (
    Id                       bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetDisposalLineBook PRIMARY KEY,
    AssetDisposalLineId      bigint            NOT NULL CONSTRAINT FK_AssetDisposalLineBook_Line REFERENCES fa.AssetDisposalLine(Id),
    BookCode                 varchar(4)        NOT NULL CONSTRAINT FK_AssetDisposalLineBook_Book REFERENCES fa.AssetBookType(Code),
    GrossValue               decimal(19,4)     NOT NULL,
    AccumulatedDepreciation  decimal(19,4)     NOT NULL,
    ExitDepreciation         decimal(19,4)     NOT NULL CONSTRAINT DF_AssetDisposalLineBook_Exit DEFAULT (0),
    ExitMonths               smallint          NOT NULL CONSTRAINT DF_AssetDisposalLineBook_ExitMonths DEFAULT (0),
    Impairment               decimal(19,4)     NOT NULL,
    RevaluationReserve       decimal(19,4)     NOT NULL,
    NetValue                 AS (GrossValue - AccumulatedDepreciation - Impairment) PERSISTED
);
CREATE UNIQUE INDEX UX_AssetDisposalLineBook_Line_Book ON fa.AssetDisposalLineBook (AssetDisposalLineId, BookCode);
CREATE INDEX IX_AssetDisposalLineBook_Book ON fa.AssetDisposalLineBook (BookCode);
GO

-- Comisia (casarea, trecerea in obiecte de inventar; M5 3.1): angajatii firmei, cu un singur presedinte.
CREATE TABLE fa.AssetDisposalMember (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetDisposalMember PRIMARY KEY,
    AssetDisposalId    bigint            NOT NULL CONSTRAINT FK_AssetDisposalMember_Disposal REFERENCES fa.AssetDisposal(Id),
    EmployeeId         int               NOT NULL CONSTRAINT FK_AssetDisposalMember_Employee REFERENCES core.Employee(Id),
    IsChairman         bit               NOT NULL CONSTRAINT DF_AssetDisposalMember_IsChairman DEFAULT (0),
    [Role]             nvarchar(100)     NULL
);
CREATE UNIQUE INDEX UX_AssetDisposalMember_Doc_Employee ON fa.AssetDisposalMember (AssetDisposalId, EmployeeId);
CREATE UNIQUE INDEX UX_AssetDisposalMember_Chairman ON fa.AssetDisposalMember (AssetDisposalId) WHERE IsChairman = 1;
CREATE INDEX IX_AssetDisposalMember_Employee ON fa.AssetDisposalMember (EmployeeId);
GO

-- Liniile salvarii: fisa si venitul (componentele active ale parintilor le adauga procedura).
CREATE TYPE fa.AssetDisposalLineList AS TABLE (
    AssetId        bigint         NOT NULL PRIMARY KEY,
    SourceLineId   bigint         NULL,
    IncomeAmount   decimal(19,2)  NULL
);
GO

-- Comisia salvarii.
CREATE TYPE fa.AssetDisposalMemberList AS TABLE (
    EmployeeId   int            NOT NULL PRIMARY KEY,
    IsChairman   bit            NOT NULL,
    [Role]       nvarchar(100)  NULL
);
GO
