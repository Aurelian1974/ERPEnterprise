-- Subventiile pentru investitii urmarite pe fisa (02.15 M7.8, raspunsul 14 al expertului contabil, plan 5.1): partea din subventia primita
-- (4751 subventii guvernamentale, 4752 imprumuturi nerambursabile cu caracter de subventii, 4758 alte sume primite cu caracter de subventii) care
-- finanteaza fisa. Primirea subventiei o contabilizeaza Finantele; registrul o reia pe 7584 odata cu amortizarea (linia GRANT_RELEASE din AML) si o
-- raporteaza in InvestmentSupport din D406 active.
CREATE TABLE fa.AssetSubsidy (
    Id              bigint          IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetSubsidy PRIMARY KEY CLUSTERED,
    CompanyId       int             NOT NULL,
    AssetId         bigint          NOT NULL CONSTRAINT FK_AssetSubsidy_Asset REFERENCES fa.Asset (Id),
    SubsidyAccount  varchar(4)      NOT NULL CONSTRAINT CK_AssetSubsidy_Account CHECK (SubsidyAccount IN ('4751', '4752', '4758')),
    Amount          decimal(19,2)   NOT NULL CONSTRAINT CK_AssetSubsidy_Amount CHECK (Amount > 0),
    GrantDate       date            NOT NULL,
    DocumentRef     nvarchar(100)   NOT NULL,
    Notes           nvarchar(400)   NULL,
    CreatedAt       datetime2(3)    NOT NULL CONSTRAINT DF_AssetSubsidy_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy       int             NOT NULL
);
GO

CREATE INDEX IX_AssetSubsidy_Asset ON fa.AssetSubsidy (AssetId) INCLUDE (Amount, SubsidyAccount, GrantDate);
CREATE INDEX IX_AssetSubsidy_Company ON fa.AssetSubsidy (CompanyId, AssetId);
GO

-- Restul primit sau dat mai departe la compunere poarta si operatia subventiei (MIG-02: constrangerea se reface aici, nu in 2026.12.234).
ALTER TABLE fa.AssetGrantTransfer DROP CONSTRAINT CK_AssetGrantTransfer_Operation;
GO

ALTER TABLE fa.AssetGrantTransfer ADD CONSTRAINT CK_AssetGrantTransfer_Operation
    CHECK (Operation IN ('DONATION', 'COUNT_SURPLUS', 'SUBSIDY_4751', 'SUBSIDY_4752', 'SUBSIDY_4758'));
GO
