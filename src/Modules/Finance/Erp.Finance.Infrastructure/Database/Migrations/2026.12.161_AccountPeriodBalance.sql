-- Soldurile lunare materializate (02.02, C5 3.1; C3 4.1, 4.2; Fin 1.26): rulajele lunii pe cont si dimensiuni, construite la inchiderea lunii
-- (dupa notele de inchidere) si sterse la redeschidere. Rulajele notelor de inchidere (SourceKind 4, fara impozitul pe profit) si soldurile
-- initiale ale anului (notele de deschidere din prima zi, SourceKind 5) stau separat, ca balanta sa le poata trata ca din linii. Abaterile de la
-- SQL-03, SQL-11 si SQL-19 sunt cele din C5, sectiunea 5 (tabel derivat, columnstore clustered). AccountingPeriod.BalancesBuiltAt marcheaza
-- lunile construite (si o luna fara note).
IF OBJECT_ID('fin.AccountPeriodBalance', 'U') IS NULL
BEGIN
    CREATE TABLE fin.AccountPeriodBalance (
        Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AccountPeriodBalance PRIMARY KEY NONCLUSTERED,
        CompanyId          int               NOT NULL CONSTRAINT FK_AccountPeriodBalance_Company REFERENCES core.Company (Id),
        ChartId            int               NOT NULL CONSTRAINT FK_AccountPeriodBalance_Chart REFERENCES fin.ChartOfAccounts (Id),
        PeriodYear         smallint          NOT NULL,
        PeriodMonth        tinyint           NOT NULL,
        AccountId          int               NOT NULL,
        PartnerId          int               NULL,
        CostCenterId       int               NULL,
        ProjectId          int               NULL,
        CurrencyCode       char(3)           NULL,
        OpeningDebitRon    decimal(19,2)     NOT NULL,
        OpeningCreditRon   decimal(19,2)     NOT NULL,
        DebitRon           decimal(19,2)     NOT NULL,
        CreditRon          decimal(19,2)     NOT NULL,
        ClosingDebitRon    decimal(19,2)     NOT NULL,
        ClosingCreditRon   decimal(19,2)     NOT NULL,
        DebitCurrency      decimal(19,2)     NULL,
        CreditCurrency     decimal(19,2)     NULL,
        BuiltAt            datetime2(3)      NOT NULL CONSTRAINT DF_AccountPeriodBalance_BuiltAt DEFAULT (sysutcdatetime()),
        BuiltFromRunId     bigint            NULL,
        CONSTRAINT CK_AccountPeriodBalance_Month CHECK (PeriodMonth BETWEEN 1 AND 12)
    );
    CREATE CLUSTERED COLUMNSTORE INDEX CCI_AccountPeriodBalance ON fin.AccountPeriodBalance;
    -- Un indice unic trateaza NULL ca valoare egala: o singura linie pe combinatie, si cu dimensiunile lipsa.
    CREATE UNIQUE NONCLUSTERED INDEX UX_AccountPeriodBalance_Key ON fin.AccountPeriodBalance
        (CompanyId, ChartId, PeriodYear, PeriodMonth, AccountId, PartnerId, CostCenterId, ProjectId, CurrencyCode);
    CREATE INDEX IX_AccountPeriodBalance_ChartId ON fin.AccountPeriodBalance (ChartId);
END;
GO

IF COL_LENGTH('fin.AccountingPeriod', 'BalancesBuiltAt') IS NULL
    ALTER TABLE fin.AccountingPeriod ADD BalancesBuiltAt datetime2(3) NULL;
GO
