-- Lipsa la inventar (02.15 M5 3.4, pasul M5.6): tratamentul fiecarei fise alese pe IMF-LIP - 1 imputata (angajatul sau tertul, suma, scadenta, actul
-- de imputare), 2 neimputabila, 3 acoperita de asigurare. Legatura e (document, fisa): liniile se reinsereaza la fiecare salvare a ciornei. Suma
-- imputata nu are TVA (Codul fiscal, normele art. 270 pct. 7 alin. 5 si art. 305 pct. 79 alin. 10): ajustarea TVA dedus o face C4 din eveniment.
CREATE TABLE fa.AssetDisposalCharge (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetDisposalCharge PRIMARY KEY,
    AssetDisposalId    bigint            NOT NULL CONSTRAINT FK_AssetDisposalCharge_Disposal REFERENCES fa.AssetDisposal(Id),
    AssetId            bigint            NOT NULL CONSTRAINT FK_AssetDisposalCharge_Asset REFERENCES fa.Asset(Id),
    Treatment          tinyint           NOT NULL CONSTRAINT CK_AssetDisposalCharge_Treatment CHECK (Treatment IN (1, 2, 3)),
    EmployeeId         int               NULL CONSTRAINT FK_AssetDisposalCharge_Employee REFERENCES core.Employee(Id),
    PartnerId          int               NULL CONSTRAINT FK_AssetDisposalCharge_Partner REFERENCES core.Partner(Id),
    Amount             decimal(19,2)     NULL,
    DueDate            date              NULL,
    DecisionRef        nvarchar(100)     NULL,
    CONSTRAINT CK_AssetDisposalCharge_Person CHECK (
        (Treatment = 1 AND Amount IS NOT NULL AND Amount > 0
            AND ((EmployeeId IS NOT NULL AND PartnerId IS NULL) OR (EmployeeId IS NULL AND PartnerId IS NOT NULL)))
        OR (Treatment <> 1 AND EmployeeId IS NULL AND PartnerId IS NULL AND Amount IS NULL))
);
GO

CREATE UNIQUE INDEX UX_AssetDisposalCharge_Doc_Asset ON fa.AssetDisposalCharge (AssetDisposalId, AssetId);
CREATE INDEX IX_AssetDisposalCharge_Asset ON fa.AssetDisposalCharge (AssetId);
CREATE INDEX IX_AssetDisposalCharge_Employee ON fa.AssetDisposalCharge (EmployeeId) WHERE EmployeeId IS NOT NULL;
CREATE INDEX IX_AssetDisposalCharge_Partner ON fa.AssetDisposalCharge (PartnerId) WHERE PartnerId IS NOT NULL;
GO

CREATE TYPE fa.AssetDisposalChargeList AS TABLE (
    AssetId       bigint          NOT NULL PRIMARY KEY,
    Treatment     tinyint         NOT NULL,
    EmployeeId    int             NULL,
    PartnerId     int             NULL,
    Amount        decimal(19,2)   NULL,
    DueDate       date            NULL,
    DecisionRef   nvarchar(100)   NULL
);
GO
