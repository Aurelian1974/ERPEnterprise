-- Structura juridica a firmei (02.01, 3.1.1; Docs/structura-firma-handoff_v1.md, decizia lui Aurelian din 03.12.2026):
-- * Societatea = core.Company; sediul social = adresa firmei (exact unul, versionat in core.CompanyVersion), nu un rand in core.Branch.
-- * core.Branch primeste tipul: 1 sucursala (fara personalitate juridica, inmatriculata separat la ORC, cu CUI propriu, direct sub
--   firma) sau 2 punct de lucru (mentiune la ORC; direct sub firma sau sub o sucursala a aceleiasi firme, prin cheia compusa).
--   Punctele de lucru existente raman puncte de lucru.
-- * Numarul de salariati si „sediul desemnat” sunt singurele date manuale ale statutului fiscal (core.fn_SecondaryEstablishmentStatus).
-- * core.SecondaryEstablishmentRule: pragul de salariati al sediilor secundare platitoare de salarii, pe perioade (fiscal versionat).
-- * core.CompanyShareholding: participatiile la capital; filiala = detinere peste 50% de catre o firma din instalare (calculata).
--   Detinatorul e o firma din instalare sau o societate din afara grupului (denumire, tara si cod fiscal, fara fisa proprie).

ALTER TABLE core.Branch ADD
    BranchKind       tinyint      NOT NULL CONSTRAINT DF_Branch_BranchKind DEFAULT (2),
    ParentBranchId   int          NULL,
    FiscalCode       nvarchar(10) NULL,      -- sucursala: CUI-ul de la ORC; punct de lucru: CIF-ul de platitor de salarii, odata atribuit
    TradeRegisterNo  nvarchar(30) NULL,      -- sucursala: numarul de ordine din registrul comertului al judetului ei
    EmployeeCount    int          NOT NULL CONSTRAINT DF_Branch_EmployeeCount DEFAULT (0),
    IsDesignatedSeat bit          NOT NULL CONSTRAINT DF_Branch_IsDesignatedSeat DEFAULT (0);
GO

ALTER TABLE core.Branch ADD
    -- Parintele e o sucursala a aceleiasi firme (cheia compusa); tipul parintelui il verifica core.usp_Branch_Save.
    CONSTRAINT FK_Branch_Branch_Parent FOREIGN KEY (ParentBranchId, CompanyId) REFERENCES core.Branch (Id, CompanyId),
    CONSTRAINT CK_Branch_Kind CHECK (BranchKind IN (1, 2)),
    CONSTRAINT CK_Branch_Parent CHECK (ParentBranchId IS NULL OR (BranchKind = 2 AND ParentBranchId <> Id)),
    CONSTRAINT CK_Branch_FiscalCode CHECK (FiscalCode IS NULL OR (FiscalCode NOT LIKE N'%[^0-9]%' AND LEN(FiscalCode) BETWEEN 2 AND 10)),
    CONSTRAINT CK_Branch_Registration CHECK (BranchKind <> 1 OR (FiscalCode IS NOT NULL AND TradeRegisterNo IS NOT NULL)),
    CONSTRAINT CK_Branch_EmployeeCount CHECK (EmployeeCount >= 0),
    CONSTRAINT CK_Branch_DesignatedSeat CHECK (IsDesignatedSeat = 0 OR BranchKind = 2);
GO

CREATE UNIQUE INDEX UX_Branch_FiscalCode ON core.Branch (FiscalCode) WHERE FiscalCode IS NOT NULL;
CREATE INDEX IX_Branch_ParentBranchId ON core.Branch (ParentBranchId) WHERE ParentBranchId IS NOT NULL;
GO

CREATE TABLE core.SecondaryEstablishmentRule (
    ValidFrom      date          NOT NULL CONSTRAINT PK_SecondaryEstablishmentRule PRIMARY KEY,
    MinEmployees   smallint      NOT NULL,
    LegalReference nvarchar(300) NOT NULL,
    CreatedAt      datetime2(3)  NOT NULL CONSTRAINT DF_SecondaryEstablishmentRule_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_SecondaryEstablishmentRule_MinEmployees CHECK (MinEmployees >= 1)
);
GO

CREATE TABLE core.CompanyShareholding (
    Id                       int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CompanyShareholding PRIMARY KEY,
    HeldCompanyId            int               NOT NULL CONSTRAINT FK_CompanyShareholding_Company_Held REFERENCES core.Company (Id),
    HolderCompanyId          int               NULL CONSTRAINT FK_CompanyShareholding_Company_Holder REFERENCES core.Company (Id),
    ExternalHolderName       nvarchar(200)     NULL,
    ExternalHolderCountryCode char(2)          NULL CONSTRAINT FK_CompanyShareholding_Country REFERENCES core.Country (Code),
    ExternalHolderFiscalCode nvarchar(30)      NULL,
    CapitalPercent           decimal(5,2)      NOT NULL,
    CreatedAt                datetime2(3)      NOT NULL CONSTRAINT DF_CompanyShareholding_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy                int               NOT NULL,
    ModifiedAt               datetime2(3)      NULL,
    ModifiedBy               int               NULL,
    RowVersion               rowversion        NOT NULL,
    ExternalHolderKey        AS (ExternalHolderName COLLATE Latin1_General_100_CI_AI_SC_UTF8) PERSISTED,   -- unicitate fara majuscule si diacritice
    CONSTRAINT CK_CompanyShareholding_Percent CHECK (CapitalPercent > 0 AND CapitalPercent <= 100),
    CONSTRAINT CK_CompanyShareholding_Holder CHECK (
        (HolderCompanyId IS NOT NULL AND ExternalHolderName IS NULL AND ExternalHolderCountryCode IS NULL AND ExternalHolderFiscalCode IS NULL)
        OR (HolderCompanyId IS NULL AND ExternalHolderName IS NOT NULL AND ExternalHolderCountryCode IS NOT NULL)),
    CONSTRAINT CK_CompanyShareholding_NotSelf CHECK (HolderCompanyId IS NULL OR HolderCompanyId <> HeldCompanyId)
);
CREATE UNIQUE INDEX UX_CompanyShareholding_Company ON core.CompanyShareholding (HeldCompanyId, HolderCompanyId) WHERE HolderCompanyId IS NOT NULL;
CREATE UNIQUE INDEX UX_CompanyShareholding_External ON core.CompanyShareholding (HeldCompanyId, ExternalHolderKey) WHERE HolderCompanyId IS NULL;
CREATE INDEX IX_CompanyShareholding_HolderCompanyId ON core.CompanyShareholding (HolderCompanyId) INCLUDE (HeldCompanyId, CapitalPercent)
    WHERE HolderCompanyId IS NOT NULL;
GO
