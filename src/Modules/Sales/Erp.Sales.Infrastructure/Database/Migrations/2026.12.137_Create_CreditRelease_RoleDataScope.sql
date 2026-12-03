-- Vanzari V1.3 (02.03, V1 3.7, 4.3 si 7): deblocarile unice ale creditului si vizibilitatea pe portofoliu a rolurilor.
-- Deblocarea e pe un document anume (DocumentType + DocumentId) sau pe client, pentru o suma si un termen; se consuma o singura data si nu schimba
-- limita. Vizibilitatea (SalesDataScope) sta pe rol: 1 toti clientii firmei · 2 echipa mea · 3 doar portofoliul meu; rolul fara rand nu restrange.

CREATE TABLE sales.CreditRelease (
    Id                   bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_CreditRelease PRIMARY KEY,
    CompanyId            int               NOT NULL CONSTRAINT FK_CreditRelease_Company REFERENCES core.Company (Id),
    PartnerId            int               NOT NULL CONSTRAINT FK_CreditRelease_Partner REFERENCES core.Partner (Id),
    DocumentType         varchar(50)       NULL,
    DocumentId           bigint            NULL,
    DocumentRef          nvarchar(50)      NULL,
    Amount               decimal(19,4)     NOT NULL,
    ValidUntil           datetime2(0)      NOT NULL,
    ReasonCodeId         int               NOT NULL CONSTRAINT FK_CreditRelease_Reason REFERENCES sales.ReasonCode (Id),
    Note                 nvarchar(500)     NULL,
    GrantedBy            int               NOT NULL CONSTRAINT FK_CreditRelease_GrantedBy REFERENCES core.[User] (Id),
    GrantedAt            datetime2(3)      NOT NULL CONSTRAINT DF_CreditRelease_GrantedAt DEFAULT (sysutcdatetime()),
    ConsumedAt           datetime2(3)      NULL,
    ConsumedDocumentType varchar(50)       NULL,
    ConsumedDocumentId   bigint            NULL,
    RevokedAt            datetime2(3)      NULL,
    RevokedBy            int               NULL CONSTRAINT FK_CreditRelease_RevokedBy REFERENCES core.[User] (Id),
    RevokeNote           nvarchar(300)     NULL,
    RowVersion           rowversion        NOT NULL,
    CONSTRAINT CK_CreditRelease_Amount CHECK (Amount > 0),
    CONSTRAINT CK_CreditRelease_Document CHECK ((DocumentType IS NULL AND DocumentId IS NULL) OR (DocumentType IS NOT NULL AND DocumentId IS NOT NULL)),
    CONSTRAINT CK_CreditRelease_State CHECK (ConsumedAt IS NULL OR RevokedAt IS NULL)
);
CREATE INDEX IX_CreditRelease_Open ON sales.CreditRelease (CompanyId, PartnerId, ValidUntil) WHERE ConsumedAt IS NULL AND RevokedAt IS NULL;
GO

CREATE TABLE sales.RoleDataScope (
    RoleId     int          NOT NULL CONSTRAINT PK_RoleDataScope PRIMARY KEY CONSTRAINT FK_RoleDataScope_Role REFERENCES core.Role (Id),
    Scope      tinyint      NOT NULL,
    CreatedAt  datetime2(3) NOT NULL CONSTRAINT DF_RoleDataScope_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy  int          NOT NULL,
    ModifiedAt datetime2(3) NULL,
    ModifiedBy int          NULL,
    CONSTRAINT CK_RoleDataScope_Scope CHECK (Scope BETWEEN 1 AND 3)
);
GO
