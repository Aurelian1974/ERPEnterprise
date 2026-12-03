-- Achizitii A7.3 (02.04, A7 3.3, 4.2): criteriile de evaluare ale firmei, campaniile, evaluarea furnizorului (seria EVF) cu indicatorii copiati, criteriile notate,
-- decizia si planul de actiuni.

CREATE TABLE purch.EvaluationCriterionDef (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_EvaluationCriterionDef PRIMARY KEY,
    CompanyId   int            NOT NULL CONSTRAINT FK_EvaluationCriterionDef_Company REFERENCES core.Company (Id),
    Code        varchar(30)    NOT NULL,
    Name        nvarchar(200)  NOT NULL,
    IsRequired  bit            NOT NULL CONSTRAINT DF_EvaluationCriterionDef_Required DEFAULT (1),
    HasExpiry   bit            NOT NULL CONSTRAINT DF_EvaluationCriterionDef_Expiry DEFAULT (0),
    SortOrder   smallint       NOT NULL CONSTRAINT DF_EvaluationCriterionDef_Sort DEFAULT (0),
    IsActive    bit            NOT NULL CONSTRAINT DF_EvaluationCriterionDef_Active DEFAULT (1)
);
CREATE UNIQUE INDEX UX_EvaluationCriterionDef ON purch.EvaluationCriterionDef (CompanyId, Code);
GO

-- Status: 1 Ciorna, 2 Lansata.
CREATE TABLE purch.SupplierEvaluationCampaign (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierEvaluationCampaign PRIMARY KEY,
    CompanyId   int            NOT NULL CONSTRAINT FK_SupplierEvaluationCampaign_Company REFERENCES core.Company (Id),
    Code        nvarchar(30)   NOT NULL,
    Name        nvarchar(200)  NOT NULL,
    PeriodFrom  date           NOT NULL,
    PeriodTo    date           NOT NULL,
    [Status]    tinyint        NOT NULL CONSTRAINT DF_SupplierEvaluationCampaign_Status DEFAULT (1),
    LaunchedAt  datetime2(3)   NULL,
    CreatedAt   datetime2(3)   NOT NULL CONSTRAINT DF_SupplierEvaluationCampaign_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy   int            NOT NULL
);
CREATE UNIQUE INDEX UX_SupplierEvaluationCampaign ON purch.SupplierEvaluationCampaign (CompanyId, Code);
GO

-- Status: 1 Ciorna, 2 Trimisa la aprobare, 3 Validata, 9 Anulata. Decision: 1 Aprobat, 2 Aprobat conditionat, 3 Neaprobat. Clasele: 1 A, 2 B, 3 C, 9 date insuficiente.
CREATE TABLE purch.SupplierEvaluation (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierEvaluation PRIMARY KEY,
    CompanyId           int            NOT NULL CONSTRAINT FK_SupplierEvaluation_Company REFERENCES core.Company (Id),
    Number              nvarchar(30)   NULL,
    CampaignId          int            NULL CONSTRAINT FK_SupplierEvaluation_Campaign REFERENCES purch.SupplierEvaluationCampaign (Id),
    PartnerId           int            NOT NULL CONSTRAINT FK_SupplierEvaluation_Partner REFERENCES core.Partner (Id),
    BuyerUserId         int            NULL CONSTRAINT FK_SupplierEvaluation_Buyer REFERENCES core.[User] (Id),
    PeriodFrom          date           NOT NULL,
    PeriodTo            date           NOT NULL,
    Deliveries          int            NOT NULL CONSTRAINT DF_SupplierEvaluation_Deliveries DEFAULT (0),
    OtdPct              decimal(9,2)   NULL,
    InFullPct           decimal(9,2)   NULL,
    OtifPct             decimal(9,2)   NULL,
    QualityIssuePct     decimal(9,4)   NULL,
    PriceDeviationPct   decimal(9,4)   NULL,
    InvoiceMatchPct     decimal(9,2)   NULL,
    RfqResponsePct      decimal(9,2)   NULL,
    ActualLeadTimeDays  decimal(9,2)   NULL,
    SpendRon            decimal(19,4)  NOT NULL CONSTRAINT DF_SupplierEvaluation_Spend DEFAULT (0),
    CalculatedScore     decimal(9,2)   NULL,
    CalculatedClass     tinyint        NOT NULL CONSTRAINT DF_SupplierEvaluation_CalcClass DEFAULT (9),
    ManualScore         decimal(9,2)   NULL,
    FinalScore          decimal(9,2)   NULL,
    FinalClass          tinyint        NOT NULL CONSTRAINT DF_SupplierEvaluation_FinalClass DEFAULT (9),
    ProposedDecision    tinyint        NULL,
    Decision            tinyint        NULL,
    DecisionReason      nvarchar(500)  NULL,
    NextEvaluationDate  date           NULL,
    [Status]            tinyint        NOT NULL CONSTRAINT DF_SupplierEvaluation_Status DEFAULT (1),
    SubmittedAt         datetime2(3)   NULL,
    ApprovedBy          int            NULL,
    ApprovedAt          datetime2(3)   NULL,
    ReturnComment       nvarchar(500)  NULL,
    CreatedAt           datetime2(3)   NOT NULL CONSTRAINT DF_SupplierEvaluation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int            NOT NULL,
    ModifiedAt          datetime2(3)   NULL,
    ModifiedBy          int            NULL,
    RowVersion          rowversion     NOT NULL,
    CONSTRAINT CK_SupplierEvaluation_Status CHECK ([Status] IN (1, 2, 3, 9)),
    CONSTRAINT CK_SupplierEvaluation_Decision CHECK (Decision IS NULL OR Decision IN (1, 2, 3)),
    CONSTRAINT CK_SupplierEvaluation_Period CHECK (PeriodTo >= PeriodFrom)
);
CREATE UNIQUE INDEX UX_SupplierEvaluation_Number ON purch.SupplierEvaluation (CompanyId, Number) WHERE Number IS NOT NULL;
-- 53802: o singura evaluare activa pe furnizor si perioada.
CREATE UNIQUE INDEX UX_SupplierEvaluation_Active ON purch.SupplierEvaluation (CompanyId, PartnerId, PeriodFrom, PeriodTo) WHERE [Status] IN (1, 2, 3);
CREATE INDEX IX_SupplierEvaluation_Partner ON purch.SupplierEvaluation (CompanyId, PartnerId, PeriodTo DESC);
CREATE INDEX IX_SupplierEvaluation_Next ON purch.SupplierEvaluation (NextEvaluationDate) WHERE [Status] = 3;
GO

CREATE TABLE purch.SupplierEvaluationCriterion (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierEvaluationCriterion PRIMARY KEY,
    EvaluationId  bigint         NOT NULL CONSTRAINT FK_SupplierEvaluationCriterion_Evaluation REFERENCES purch.SupplierEvaluation (Id),
    CriterionId   int            NOT NULL CONSTRAINT FK_SupplierEvaluationCriterion_Def REFERENCES purch.EvaluationCriterionDef (Id),
    Rating        tinyint        NULL,
    Notes         nvarchar(500)  NULL,
    ExpiresOn     date           NULL,
    CONSTRAINT UQ_SupplierEvaluationCriterion UNIQUE (EvaluationId, CriterionId),
    CONSTRAINT CK_SupplierEvaluationCriterion_Rating CHECK (Rating IS NULL OR Rating BETWEEN 1 AND 5)
);
CREATE INDEX IX_SupplierEvaluationCriterion_Expires ON purch.SupplierEvaluationCriterion (ExpiresOn) WHERE ExpiresOn IS NOT NULL;
GO

-- ResponsibleSide: 1 la noi, 2 la furnizor. Status: 1 Deschisa, 2 In lucru, 3 Inchisa.
CREATE TABLE purch.SupplierEvaluationAction (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierEvaluationAction PRIMARY KEY,
    EvaluationId     bigint         NOT NULL CONSTRAINT FK_SupplierEvaluationAction_Evaluation REFERENCES purch.SupplierEvaluation (Id),
    Description      nvarchar(500)  NOT NULL,
    ResponsibleSide  tinyint        NOT NULL,
    Responsible      nvarchar(200)  NULL,
    DueDate          date           NOT NULL,
    [Status]         tinyint        NOT NULL CONSTRAINT DF_SupplierEvaluationAction_Status DEFAULT (1),
    CONSTRAINT CK_SupplierEvaluationAction_Values CHECK (ResponsibleSide IN (1, 2) AND [Status] IN (1, 2, 3))
);
CREATE INDEX IX_SupplierEvaluationAction_Due ON purch.SupplierEvaluationAction (DueDate) WHERE [Status] <> 3;
GO
