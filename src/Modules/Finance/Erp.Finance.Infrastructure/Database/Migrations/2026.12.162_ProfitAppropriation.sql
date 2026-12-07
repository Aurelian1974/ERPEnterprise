-- Repartizarea profitului dupa hotararea AGA (02.02, C3 3.6 pasul 6; Fin 1.27): sablonul scrie o nota manuala ciorna (117 = 457, 106x, 1012),
-- legata aici de anul financiar, de hotararea AGA (data, numar, fisierul atasat) si de suma repartizata. Nota se valideaza prin fluxul obisnuit
-- al notelor manuale (C2 4.3).
IF OBJECT_ID('fin.ProfitAppropriation', 'U') IS NULL
BEGIN
    CREATE TABLE fin.ProfitAppropriation (
        Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ProfitAppropriation PRIMARY KEY,
        CompanyId       int               NOT NULL CONSTRAINT FK_ProfitAppropriation_Company REFERENCES core.Company (Id),
        FiscalYearId    int               NOT NULL CONSTRAINT FK_ProfitAppropriation_FiscalYear REFERENCES fin.FiscalYear (Id),
        DecisionDate    date              NOT NULL,
        DecisionNumber  nvarchar(50)      NOT NULL,
        AmountRon       decimal(19,2)     NOT NULL,
        EntryId         bigint            NOT NULL CONSTRAINT FK_ProfitAppropriation_Entry REFERENCES fin.JournalEntry (Id),
        AttachmentId    int               NULL CONSTRAINT FK_ProfitAppropriation_Attachment REFERENCES core.Attachment (Id),
        CreatedAt       datetime2(3)      NOT NULL CONSTRAINT DF_ProfitAppropriation_CreatedAt DEFAULT (sysutcdatetime()),
        CreatedBy       int               NOT NULL,
        ModifiedAt      datetime2(3)      NULL,
        ModifiedBy      int               NULL,
        RowVersion      rowversion        NOT NULL,
        CONSTRAINT UQ_ProfitAppropriation_EntryId UNIQUE (EntryId),
        CONSTRAINT CK_ProfitAppropriation_Amount CHECK (AmountRon > 0)
    );
    CREATE INDEX IX_ProfitAppropriation_FiscalYearId ON fin.ProfitAppropriation (FiscalYearId);
    CREATE INDEX IX_ProfitAppropriation_CompanyId ON fin.ProfitAppropriation (CompanyId);
    CREATE INDEX IX_ProfitAppropriation_AttachmentId ON fin.ProfitAppropriation (AttachmentId) WHERE AttachmentId IS NOT NULL;
END;
GO
