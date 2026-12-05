-- Regulile e-Factura pe data (02.03 V5 3.7, pasul V5.5): ce facturi intra in e-Factura, dupa tipul clientului, de la o data. Ca la e-Transport,
-- regulile livrate (CompanyId gol, IsSystem, seed 11_EInvoiceScopeRules.sql) se pot doar activa sau dezactiva, iar firma isi adauga regulile ei;
-- regula firmei are prioritate fata de cea livrata pe acelasi domeniu, apoi cea cu ValidFrom cel mai recent. Fara regula: factura nu se trimite.
-- PartnerScope: 1 persoana juridica din Romania (B2B, B2G) · 2 persoana fizica din Romania (B2C) · 3 client din UE · 4 client din afara UE.
-- Mode: 0 nu se trimite · 1 se trimite · 2 dupa setarea firmei EInvoiceForeignPartners.

CREATE TABLE sales.EInvoiceScopeRule (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_EInvoiceScopeRule PRIMARY KEY,
    CompanyId    int            NULL     CONSTRAINT FK_EInvoiceScopeRule_Company REFERENCES core.Company (Id),
    Code         nvarchar(20)   NOT NULL,
    CodeKey      AS UPPER(Code) PERSISTED,
    Name         nvarchar(150)  NOT NULL,
    PartnerScope tinyint        NOT NULL,
    Mode         tinyint        NOT NULL,
    ValidFrom    date           NOT NULL,
    ValidTo      date           NULL,
    LegalBasis   nvarchar(200)  NULL,
    IsActive     bit            NOT NULL CONSTRAINT DF_EInvoiceScopeRule_IsActive DEFAULT (1),
    IsSystem     bit            NOT NULL CONSTRAINT DF_EInvoiceScopeRule_IsSystem DEFAULT (0),
    CreatedAt    datetime2(3)   NOT NULL CONSTRAINT DF_EInvoiceScopeRule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy    int            NOT NULL,
    ModifiedAt   datetime2(3)   NULL,
    ModifiedBy   int            NULL,
    RowVersion   rowversion     NOT NULL,
    CONSTRAINT CK_EInvoiceScopeRule_Values CHECK (PartnerScope BETWEEN 1 AND 4 AND Mode IN (0, 1, 2) AND (ValidTo IS NULL OR ValidTo >= ValidFrom))
);
CREATE UNIQUE INDEX UX_EInvoiceScopeRule_Code ON sales.EInvoiceScopeRule (CompanyId, CodeKey);
CREATE INDEX IX_EInvoiceScopeRule_Scope ON sales.EInvoiceScopeRule (PartnerScope, IsActive);
GO
