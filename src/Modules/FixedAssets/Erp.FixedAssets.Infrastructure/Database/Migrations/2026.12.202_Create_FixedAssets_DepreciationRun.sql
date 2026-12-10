-- 02.15 M3.4 Fisa de amortizare lunara (documentul AML, M3 3.2): antetul pe firma si luna, liniile pe fisa si regim (cota din planul curent,
-- recuperarile lunilor neincluse, transferul surplusului din reevaluare cand vine M4) si exceptiile (fise sarite sau de verificat).

-- Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat (ciorna renuntata). Un singur document activ (ciorna sau validat) pe firma si luna: dupa
-- stornare se genereaza o ciorna noua pentru aceeasi luna (M3 3.4). GeneratedBy: 1 job · 2 utilizator.
CREATE TABLE fa.DepreciationRun (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DepreciationRun PRIMARY KEY,
    CompanyId          int               NOT NULL CONSTRAINT FK_DepreciationRun_Company REFERENCES core.Company(Id),
    TransactionTypeId  int               NOT NULL CONSTRAINT FK_DepreciationRun_TransactionType REFERENCES core.TransactionType(Id),
    Number             nvarchar(30)      NULL,
    NumberKey          AS UPPER(Number) PERSISTED,
    PeriodMonth        date              NOT NULL CONSTRAINT CK_DepreciationRun_Month CHECK (DAY(PeriodMonth) = 1),
    AccountingDate     date              NOT NULL,
    Status             tinyint           NOT NULL CONSTRAINT DF_DepreciationRun_Status DEFAULT (1) CONSTRAINT CK_DepreciationRun_Status CHECK (Status IN (1, 3, 8, 9)),
    BookAmount         decimal(19,2)     NOT NULL CONSTRAINT DF_DepreciationRun_Book DEFAULT (0),
    TaxAmount          decimal(19,2)     NOT NULL CONSTRAINT DF_DepreciationRun_Tax DEFAULT (0),
    IfrsAmount         decimal(19,2)     NOT NULL CONSTRAINT DF_DepreciationRun_Ifrs DEFAULT (0),
    SurplusAmount      decimal(19,2)     NOT NULL CONSTRAINT DF_DepreciationRun_Surplus DEFAULT (0),
    AssetCount         int               NOT NULL CONSTRAINT DF_DepreciationRun_Assets DEFAULT (0),
    GeneratedBy        tinyint           NOT NULL CONSTRAINT CK_DepreciationRun_GeneratedBy CHECK (GeneratedBy IN (1, 2)),
    GeneratedAt        datetime2(3)      NOT NULL,
    ValidatedAt        datetime2(3)      NULL,
    ValidatedBy        int               NULL,
    ReversalDate       date              NULL,
    ReversalReason     nvarchar(500)     NULL,
    ReversedAt         datetime2(3)      NULL,
    ReversedBy         int               NULL,
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_DepreciationRun_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy          int               NOT NULL,
    ModifiedAt         datetime2(3)      NULL,
    ModifiedBy         int               NULL,
    RowVersion         rowversion        NOT NULL,
    CONSTRAINT CK_DepreciationRun_Number CHECK (Status IN (1, 9) OR Number IS NOT NULL),
    CONSTRAINT CK_DepreciationRun_Reversal CHECK (Status <> 8 OR ReversalDate IS NOT NULL),
    CONSTRAINT CK_DepreciationRun_AccountingDate CHECK (AccountingDate = EOMONTH(PeriodMonth))
);
CREATE UNIQUE INDEX UX_DepreciationRun_Company_Month ON fa.DepreciationRun (CompanyId, PeriodMonth) WHERE Status IN (1, 3);
CREATE UNIQUE INDEX UX_DepreciationRun_Company_Number ON fa.DepreciationRun (CompanyId, NumberKey) WHERE Number IS NOT NULL;
CREATE INDEX IX_DepreciationRun_Company_Status ON fa.DepreciationRun (CompanyId, Status, PeriodMonth);
CREATE INDEX IX_DepreciationRun_TransactionType ON fa.DepreciationRun (TransactionTypeId);
GO

-- O linie pe fisa, regim si luna planului: REGULAR (luna documentului), CATCH_UP (o luna anterioara neinclusa, cu motiv), SURPLUS_TRANSFER (105 = 1175).
-- CostCenterId: centrul de cost de la sfarsitul lunii (decizia 4). IsLastMonth: fisa e amortizata complet cu aceasta linie (trece in starea 4).
CREATE TABLE fa.DepreciationRunLine (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DepreciationRunLine PRIMARY KEY,
    DepreciationRunId   bigint            NOT NULL CONSTRAINT FK_DepreciationRunLine_Run REFERENCES fa.DepreciationRun(Id),
    AssetId             bigint            NOT NULL CONSTRAINT FK_DepreciationRunLine_Asset REFERENCES fa.Asset(Id),
    BookCode            varchar(4)        NOT NULL CONSTRAINT FK_DepreciationRunLine_Book REFERENCES fa.AssetBookType(Code),
    AssetGroupId        int               NOT NULL CONSTRAINT FK_DepreciationRunLine_Group REFERENCES fa.AssetGroup(Id),
    CostCenterId        int               NULL CONSTRAINT FK_DepreciationRunLine_CostCenter REFERENCES core.DimensionValue(Id),
    LineKind            varchar(20)       NOT NULL CONSTRAINT CK_DepreciationRunLine_Kind CHECK (LineKind IN ('REGULAR', 'CATCH_UP', 'SURPLUS_TRANSFER')),
    PlanMonth           date              NOT NULL CONSTRAINT CK_DepreciationRunLine_PlanMonth CHECK (DAY(PlanMonth) = 1),
    Amount              decimal(19,2)     NOT NULL CONSTRAINT CK_DepreciationRunLine_Amount CHECK (Amount >= 0),
    Units               decimal(19,4)     NULL,
    IsLastMonth         bit               NOT NULL CONSTRAINT DF_DepreciationRunLine_Last DEFAULT (0),
    Reason              nvarchar(300)     NULL,
    CONSTRAINT CK_DepreciationRunLine_Reason CHECK (LineKind <> 'CATCH_UP' OR Reason IS NOT NULL)
);
CREATE UNIQUE INDEX UX_DepreciationRunLine_Run_Asset ON fa.DepreciationRunLine (DepreciationRunId, AssetId, BookCode, LineKind, PlanMonth);
CREATE INDEX IX_DepreciationRunLine_Run_Posting ON fa.DepreciationRunLine (DepreciationRunId, BookCode, AssetGroupId, CostCenterId) INCLUDE (Amount, LineKind);
CREATE INDEX IX_DepreciationRunLine_Asset ON fa.DepreciationRunLine (AssetId);
CREATE INDEX IX_DepreciationRunLine_Group ON fa.DepreciationRunLine (AssetGroupId);
CREATE INDEX IX_DepreciationRunLine_CostCenter ON fa.DepreciationRunLine (CostCenterId) WHERE CostCenterId IS NOT NULL;
CREATE INDEX IX_DepreciationRunLine_Book ON fa.DepreciationRunLine (BookCode);
GO

-- Fisele sarite sau de verificat (M3 3.2 pasul 4): fara PIF de peste 30 de zile, fara citire, fara centru de cost (blocant cu DepreciationByCostCenter),
-- suspendate, amortizate complet in luna.
CREATE TABLE fa.DepreciationRunException (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DepreciationRunException PRIMARY KEY,
    DepreciationRunId   bigint            NOT NULL CONSTRAINT FK_DepreciationRunException_Run REFERENCES fa.DepreciationRun(Id),
    AssetId             bigint            NOT NULL CONSTRAINT FK_DepreciationRunException_Asset REFERENCES fa.Asset(Id),
    BookCode            varchar(4)        NULL,
    Kind                varchar(30)       NOT NULL CONSTRAINT CK_DepreciationRunException_Kind CHECK (Kind IN ('NO_COMMISSIONING', 'NO_READING',
                                              'COST_CENTER_MISSING', 'SUSPENDED', 'FULLY_DEPRECIATED')),
    IsBlocking          bit               NOT NULL,
    Detail              nvarchar(300)     NULL
);
CREATE INDEX IX_DepreciationRunException_Run ON fa.DepreciationRunException (DepreciationRunId, Kind);
CREATE INDEX IX_DepreciationRunException_Asset ON fa.DepreciationRunException (AssetId);
GO
