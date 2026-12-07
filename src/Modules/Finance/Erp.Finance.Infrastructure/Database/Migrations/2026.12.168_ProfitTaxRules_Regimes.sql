-- 02.02 Contabilitate, C4.6b (RAMAS 1.34): regulile versionate ale impozitului pe profit (procente si limite din Codul fiscal, cu data de vigoare),
-- regimul firmei pe perioade (1 impozit pe profit, 2 microintreprindere; cota proprie optionala) si tratamentele fiscale noi ale conturilor:
-- 5 cheltuieli sociale (deductibile in limita unui procent din cheltuielile cu salariile), 6 sponsorizari (nedeductibile, scazute din impozit
-- ca credit fiscal in limitele legii).
CREATE TABLE fin.ProfitTaxRule (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ProfitTaxRule PRIMARY KEY,
    Code         varchar(40)       NOT NULL,
    ValidFrom    date              NOT NULL,
    Value        decimal(19,6)     NOT NULL,
    Description  nvarchar(300)     NOT NULL,
    CreatedAt    datetime2(3)      NOT NULL CONSTRAINT DF_ProfitTaxRule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy    int               NOT NULL,
    CONSTRAINT UQ_ProfitTaxRule_Code_ValidFrom UNIQUE (Code, ValidFrom)
);

CREATE TABLE fin.ProfitTaxRegime (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ProfitTaxRegime PRIMARY KEY,
    CompanyId    int               NOT NULL CONSTRAINT FK_ProfitTaxRegime_Company REFERENCES core.Company (Id),
    ValidFrom    date              NOT NULL,
    Regime       tinyint           NOT NULL,
    Rate         decimal(5,2)      NULL,
    Note         nvarchar(300)     NULL,
    CreatedAt    datetime2(3)      NOT NULL CONSTRAINT DF_ProfitTaxRegime_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy    int               NOT NULL,
    ModifiedAt   datetime2(3)      NULL,
    ModifiedBy   int               NULL,
    RowVersion   rowversion        NOT NULL,
    CONSTRAINT UQ_ProfitTaxRegime_Company_ValidFrom UNIQUE (CompanyId, ValidFrom),
    CONSTRAINT CK_ProfitTaxRegime_Regime CHECK (Regime IN (1, 2)),
    CONSTRAINT CK_ProfitTaxRegime_Rate CHECK (Rate IS NULL OR Rate BETWEEN 0 AND 100)
);

ALTER TABLE fin.GlAccount DROP CONSTRAINT CK_GlAccount_TaxTreatment;
ALTER TABLE fin.GlAccount ADD CONSTRAINT CK_GlAccount_TaxTreatment CHECK (TaxTreatment BETWEEN 1 AND 6);
GO

-- Regimul din setarile anterioare (Fin.Tax.ProfitRegime, Fin.Tax.Rate) devine primul rand al istoricului firmei.
INSERT INTO fin.ProfitTaxRegime (CompanyId, ValidFrom, Regime, Rate, Note, CreatedBy)
SELECT s.CompanyId, '20000101', ISNULL(TRY_CAST(s.Value AS tinyint), 1), TRY_CAST(r.Value AS decimal(5,2)), N'Preluat din setările firmei', 1
FROM fin.CompanySetting AS s
LEFT JOIN fin.CompanySetting AS r ON r.CompanyId = s.CompanyId AND r.Code = N'Fin.Tax.Rate'
WHERE s.Code = N'Fin.Tax.ProfitRegime' AND ISNULL(TRY_CAST(s.Value AS tinyint), 1) IN (1, 2);

-- Sponsorizarile (6582) trec de la nedeductibil la tratamentul lor, daca au ramas pe valoarea livrata.
UPDATE a SET TaxTreatment = 6, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
FROM fin.GlAccount AS a JOIN fin.ChartOfAccounts AS c ON c.Id = a.ChartId AND c.Kind = 1
WHERE a.Code = N'6582' AND a.TaxTreatment = 2;
