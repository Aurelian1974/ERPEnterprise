-- 02.02 Contabilitate, C5.2b (RAMAS 1.37): situatiile financiare pe formularele OMF 2036/2025. Categoria entitatii propusa la calcul se confirma de
-- utilizator (CategoryConfirmed; fisierul se genereaza doar cu categoria confirmata, 51982); corelatiile oficiale (fin.StatementCorrelation, pe
-- varianta: BL entitati mari si mijlocii S1002, BS entitati mici S1003, UU microentitati S1005) se verifica la fiecare calcul
-- (fin.FinancialStatementCheck; fisierul doar fara corelatii nerespectate, 51983); datele informative fara sursa contabila (F30) se completeaza
-- manual, pe elementul formularului, cu motiv (fin.FinancialStatementManualValue).
ALTER TABLE fin.FinancialStatement ADD
    CategoryConfirmed    bit           NOT NULL CONSTRAINT DF_FinancialStatement_CategoryConfirmed DEFAULT (0),
    CategoryConfirmedAt  datetime2(3)  NULL,
    CategoryConfirmedBy  int           NULL,
    Variant              char(2)       NULL,
    FailedChecks         int           NOT NULL CONSTRAINT DF_FinancialStatement_FailedChecks DEFAULT (0);

CREATE TABLE fin.StatementCorrelation (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_StatementCorrelation PRIMARY KEY,
    Variant      char(2)           NOT NULL,
    Code         varchar(20)       NOT NULL,
    Description  nvarchar(300)     NOT NULL,
    Expression   nvarchar(1000)    NOT NULL,
    ValidFrom    date              NOT NULL,
    CreatedAt    datetime2(3)      NOT NULL CONSTRAINT DF_StatementCorrelation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy    int               NOT NULL,
    CONSTRAINT CK_StatementCorrelation_Variant CHECK (Variant IN ('BL', 'BS', 'UU')),
    CONSTRAINT UQ_StatementCorrelation UNIQUE (Variant, Code, ValidFrom)
);

CREATE TABLE fin.FinancialStatementCheck (
    StatementId  int               NOT NULL CONSTRAINT FK_FinancialStatementCheck_Statement REFERENCES fin.FinancialStatement (Id),
    Code         varchar(20)       NOT NULL,
    Description  nvarchar(300)     NOT NULL,
    LeftValue    decimal(19,2)     NOT NULL,
    RightValue   decimal(19,2)     NOT NULL,
    Passed       bit               NOT NULL,
    CONSTRAINT PK_FinancialStatementCheck PRIMARY KEY (StatementId, Code)
);

CREATE TABLE fin.FinancialStatementManualValue (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_FinancialStatementManualValue PRIMARY KEY,
    StatementId  int               NOT NULL CONSTRAINT FK_FinancialStatementManualValue_Statement REFERENCES fin.FinancialStatement (Id),
    ElementCode  varchar(20)       NOT NULL,
    Amount       decimal(19,2)     NOT NULL,
    Reason       nvarchar(500)     NOT NULL,
    ModifiedAt   datetime2(3)      NOT NULL,
    ModifiedBy   int               NOT NULL,
    CONSTRAINT UQ_FinancialStatementManualValue UNIQUE (StatementId, ElementCode)
);
