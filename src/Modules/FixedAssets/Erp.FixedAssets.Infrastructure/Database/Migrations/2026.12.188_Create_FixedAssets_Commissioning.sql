-- Procesul-verbal de receptie si punere in functiune (02.15 M2 3.7; pasul M2.3): antetul, fisele (generate din liniile intrarii, PIF-MFI pe grupul
-- COMMISSION, legaturile in core.DocumentLink) cu constatarile comisiei, membrii comisiei si tipurile tabelare ale salvarii.

-- Status: 1 Ciorna · 2 Validat · 3 Stornat · 4 Anulat (ciorna renuntata). IsAutomatic: PIF-ul generat la validarea intrarii, fara comisie.
CREATE TABLE fa.AssetCommissioning (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCommissioning PRIMARY KEY,
    CompanyId           int               NOT NULL CONSTRAINT FK_AssetCommissioning_Company REFERENCES core.Company(Id),
    TransactionTypeId   int               NOT NULL CONSTRAINT FK_AssetCommissioning_TransactionType REFERENCES core.TransactionType(Id),
    Number              nvarchar(30)      NULL,
    NumberKey           AS UPPER(Number) PERSISTED,
    CommissioningDate   date              NOT NULL,
    IsAutomatic         bit               NOT NULL CONSTRAINT DF_AssetCommissioning_IsAutomatic DEFAULT (0),
    Status              tinyint           NOT NULL CONSTRAINT DF_AssetCommissioning_Status DEFAULT (1)
                                          CONSTRAINT CK_AssetCommissioning_Status CHECK (Status BETWEEN 1 AND 4),
    Notes               nvarchar(1000)    NULL,
    ValidatedAt         datetime2(3)      NULL,
    ValidatedBy         int               NULL,
    ReversalDate        date              NULL,
    ReversalReason      nvarchar(500)     NULL,
    ReversedAt          datetime2(3)      NULL,
    ReversedBy          int               NULL,
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_AssetCommissioning_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy           int               NOT NULL,
    ModifiedAt          datetime2(3)      NULL,
    ModifiedBy          int               NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT CK_AssetCommissioning_Number CHECK (Status IN (1, 4) OR Number IS NOT NULL),
    CONSTRAINT CK_AssetCommissioning_Reversal CHECK (Status <> 3 OR ReversalDate IS NOT NULL)
);
CREATE UNIQUE INDEX UX_AssetCommissioning_Company_Number ON fa.AssetCommissioning (CompanyId, NumberKey) WHERE Number IS NOT NULL;
CREATE INDEX IX_AssetCommissioning_Company_Date ON fa.AssetCommissioning (CompanyId, CommissioningDate);
CREATE INDEX IX_AssetCommissioning_TransactionType ON fa.AssetCommissioning (TransactionTypeId);
GO

-- O fisa pusa in functiune, cu linia intrarii din care vine (sursa legaturii) si constatarea comisiei: 1 Conform · 2 Cu observatii.
CREATE TABLE fa.AssetCommissioningLine (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCommissioningLine PRIMARY KEY,
    AssetCommissioningId   bigint            NOT NULL CONSTRAINT FK_AssetCommissioningLine_Commissioning REFERENCES fa.AssetCommissioning(Id),
    LineNumber             smallint          NOT NULL,
    AssetId                bigint            NOT NULL CONSTRAINT FK_AssetCommissioningLine_Asset REFERENCES fa.Asset(Id),
    SourceDocumentType     varchar(40)       NOT NULL,
    SourceDocumentId       bigint            NOT NULL,
    SourceLineId           bigint            NOT NULL,
    Finding                tinyint           NOT NULL CONSTRAINT DF_AssetCommissioningLine_Finding DEFAULT (1)
                                             CONSTRAINT CK_AssetCommissioningLine_Finding CHECK (Finding IN (1, 2)),
    Observations           nvarchar(500)     NULL,
    RowVersion             rowversion        NOT NULL,
    CONSTRAINT CK_AssetCommissioningLine_Observations CHECK (Finding = 1 OR Observations IS NOT NULL)
);
CREATE UNIQUE INDEX UX_AssetCommissioningLine_Doc_LineNumber ON fa.AssetCommissioningLine (AssetCommissioningId, LineNumber);
CREATE UNIQUE INDEX UX_AssetCommissioningLine_Doc_Asset ON fa.AssetCommissioningLine (AssetCommissioningId, AssetId);
CREATE INDEX IX_AssetCommissioningLine_Asset ON fa.AssetCommissioningLine (AssetId);
CREATE INDEX IX_AssetCommissioningLine_Source ON fa.AssetCommissioningLine (SourceDocumentType, SourceDocumentId);
GO

-- Comisia de receptie: angajatii firmei, cu un singur presedinte.
CREATE TABLE fa.AssetCommissioningMember (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCommissioningMember PRIMARY KEY,
    AssetCommissioningId   bigint            NOT NULL CONSTRAINT FK_AssetCommissioningMember_Commissioning REFERENCES fa.AssetCommissioning(Id),
    EmployeeId             int               NOT NULL CONSTRAINT FK_AssetCommissioningMember_Employee REFERENCES core.Employee(Id),
    IsChairman             bit               NOT NULL CONSTRAINT DF_AssetCommissioningMember_IsChairman DEFAULT (0),
    [Role]                 nvarchar(100)     NULL
);
CREATE UNIQUE INDEX UX_AssetCommissioningMember_Doc_Employee ON fa.AssetCommissioningMember (AssetCommissioningId, EmployeeId);
CREATE UNIQUE INDEX UX_AssetCommissioningMember_Chairman ON fa.AssetCommissioningMember (AssetCommissioningId) WHERE IsChairman = 1;
CREATE INDEX IX_AssetCommissioningMember_Employee ON fa.AssetCommissioningMember (EmployeeId);
GO

-- Liniile salvarii: linia intrarii (fisa se afla din ea) si constatarea.
CREATE TYPE fa.AssetCommissioningLineList AS TABLE (
    LineNumber          smallint       NOT NULL PRIMARY KEY,
    SourceDocumentType  varchar(40)    NOT NULL,
    SourceDocumentId    bigint         NOT NULL,
    SourceLineId        bigint         NOT NULL,
    Finding             tinyint        NOT NULL,
    Observations        nvarchar(500)  NULL
);
GO

CREATE TYPE fa.AssetCommissioningMemberList AS TABLE (
    EmployeeId  int            NOT NULL PRIMARY KEY,
    IsChairman  bit            NOT NULL,
    [Role]      nvarchar(100)  NULL
);
GO
