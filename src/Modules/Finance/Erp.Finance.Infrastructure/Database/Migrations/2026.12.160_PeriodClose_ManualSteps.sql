-- Pasii proprii ai clientului in lista de verificari la inchiderea lunii (02.02, C3 3.3; Fin 1.25): descrierea pasului si confirmarea lui pe
-- luna, de catre un utilizator, cu nota lui. Pasii proprii au IsSystem = 0; confirmarea se sterge la anularea ei.
IF COL_LENGTH('fin.PeriodCloseStepDefinition', 'Description') IS NULL
    ALTER TABLE fin.PeriodCloseStepDefinition ADD Description nvarchar(500) NULL;
GO

IF OBJECT_ID('fin.PeriodCloseStepConfirmation', 'U') IS NULL
BEGIN
    CREATE TABLE fin.PeriodCloseStepConfirmation (
        Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PeriodCloseStepConfirmation PRIMARY KEY,
        CompanyId    int               NOT NULL CONSTRAINT FK_PeriodCloseStepConfirmation_Company REFERENCES core.Company (Id),
        PeriodId     int               NOT NULL CONSTRAINT FK_PeriodCloseStepConfirmation_Period REFERENCES fin.AccountingPeriod (Id),
        StepCode     varchar(40)       NOT NULL,
        Note         nvarchar(500)     NULL,
        ConfirmedAt  datetime2(3)      NOT NULL CONSTRAINT DF_PeriodCloseStepConfirmation_ConfirmedAt DEFAULT (sysutcdatetime()),
        ConfirmedBy  int               NOT NULL,
        CONSTRAINT UQ_PeriodCloseStepConfirmation_Period_Step UNIQUE (CompanyId, PeriodId, StepCode)
    );
    CREATE INDEX IX_PeriodCloseStepConfirmation_PeriodId ON fin.PeriodCloseStepConfirmation (PeriodId);
END;
GO
