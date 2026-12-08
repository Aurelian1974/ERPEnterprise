-- Integrari ANAF I1 (02.14, 3 si 7): conexiunea OAuth, firmele deservite, coada cererilor, mesajele SPV, jurnalul apelurilor si setarile.
-- Secretele (secretul clientului, token-urile) sunt criptate cu Data Protection inainte de a ajunge aici (regula 2); SQL le pastreaza ca varbinary.
-- Cererile si mesajele se folosesc de la I2 (e-Factura emisa), I3 (primita) si I6 (e-Transport). Momentele sunt UTC.

CREATE TABLE intg.IntegrationSettings (
    Id                    int           NOT NULL CONSTRAINT PK_IntegrationSettings PRIMARY KEY,
    CallsPerMinute        int           NOT NULL CONSTRAINT DF_IntegrationSettings_CallsPerMinute DEFAULT (500),
    AccessRefreshDays     int           NOT NULL CONSTRAINT DF_IntegrationSettings_AccessRefreshDays DEFAULT (14),
    ReauthorizeAlertDays  int           NOT NULL CONSTRAINT DF_IntegrationSettings_ReauthorizeAlertDays DEFAULT (30),
    MaxAttempts           int           NOT NULL CONSTRAINT DF_IntegrationSettings_MaxAttempts DEFAULT (24),
    JavaPath              nvarchar(400) NULL,
    DukIntegratorFolder   nvarchar(400) NULL,
    DukTimeoutSeconds     int           NOT NULL CONSTRAINT DF_IntegrationSettings_DukTimeoutSeconds DEFAULT (120),
    ModifiedAt            datetime2(3)  NULL,
    ModifiedBy            int           NULL,
    RowVersion            rowversion    NOT NULL,
    CONSTRAINT CK_IntegrationSettings_Single CHECK (Id = 1),
    CONSTRAINT CK_IntegrationSettings_Values CHECK (CallsPerMinute BETWEEN 1 AND 1000 AND AccessRefreshDays BETWEEN 1 AND 80
        AND ReauthorizeAlertDays BETWEEN 1 AND 180 AND MaxAttempts BETWEEN 1 AND 100 AND DukTimeoutSeconds BETWEEN 10 AND 600)
);

CREATE TABLE intg.AnafConnection (
    Id                      int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AnafConnection PRIMARY KEY,
    Name                    nvarchar(100)     NOT NULL,
    Environment             tinyint           NOT NULL CONSTRAINT CK_AnafConnection_Environment CHECK (Environment IN (1, 2)),
    ClientId                nvarchar(200)     NOT NULL,
    ClientSecretProtected   varbinary(max)    NOT NULL,
    RedirectUri             nvarchar(400)     NOT NULL,
    AccessTokenProtected    varbinary(max)    NULL,
    AccessTokenExpiresAt    datetime2(3)      NULL,
    RefreshTokenProtected   varbinary(max)    NULL,
    RefreshTokenExpiresAt   datetime2(3)      NULL,
    AuthorizedByName        nvarchar(200)     NULL,
    AuthorizedAt            datetime2(3)      NULL,
    Status                  tinyint           NOT NULL CONSTRAINT DF_AnafConnection_Status DEFAULT (1)
                                              CONSTRAINT CK_AnafConnection_Status CHECK (Status BETWEEN 1 AND 5),
    CreatedAt               datetime2(3)      NOT NULL CONSTRAINT DF_AnafConnection_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy               int               NOT NULL,
    ModifiedAt              datetime2(3)      NULL,
    ModifiedBy              int               NULL,
    RowVersion              rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_AnafConnection_Name ON intg.AnafConnection (Name);

CREATE TABLE intg.AnafCompany (
    Id                   int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AnafCompany PRIMARY KEY,
    CompanyId            int               NOT NULL CONSTRAINT FK_AnafCompany_Company REFERENCES core.Company (Id),
    ConnectionId         int               NOT NULL CONSTRAINT FK_AnafCompany_Connection REFERENCES intg.AnafConnection (Id),
    Cif                  varchar(13)       NOT NULL,
    EInvoiceSendEnabled  bit               NOT NULL CONSTRAINT DF_AnafCompany_EInvoiceSendEnabled DEFAULT (0),
    EInvoiceInboxEnabled bit               NOT NULL CONSTRAINT DF_AnafCompany_EInvoiceInboxEnabled DEFAULT (0),
    ETransportEnabled    bit               NOT NULL CONSTRAINT DF_AnafCompany_ETransportEnabled DEFAULT (0),
    InboxSyncedUntil     datetime2(3)      NULL,
    CreatedAt            datetime2(3)      NOT NULL CONSTRAINT DF_AnafCompany_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy            int               NOT NULL,
    ModifiedAt           datetime2(3)      NULL,
    ModifiedBy           int               NULL,
    RowVersion           rowversion        NOT NULL,
    CONSTRAINT CK_AnafCompany_Cif CHECK (Cif NOT LIKE '%[^0-9]%' AND LEN(Cif) BETWEEN 2 AND 10)
);
CREATE UNIQUE INDEX UX_AnafCompany_CompanyId ON intg.AnafCompany (CompanyId);
CREATE INDEX IX_AnafCompany_ConnectionId ON intg.AnafCompany (ConnectionId);

CREATE TABLE intg.AnafMessage (
    Id              bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AnafMessage PRIMARY KEY,
    ConnectionId    int                  NOT NULL CONSTRAINT FK_AnafMessage_Connection REFERENCES intg.AnafConnection (Id),
    AnafId          bigint               NOT NULL,
    CompanyId       int                  NOT NULL CONSTRAINT FK_AnafMessage_Company REFERENCES core.Company (Id),
    Cif             varchar(13)          NOT NULL,
    Kind            char(1)              NOT NULL CONSTRAINT CK_AnafMessage_Kind CHECK (Kind IN ('T', 'E', 'P', 'R')),
    UploadIndex     bigint               NULL,
    IssuerCif       varchar(13)          NULL,
    BuyerCif        varchar(13)          NULL,
    CreatedAtAnaf   datetime2(3)         NOT NULL,
    Details         nvarchar(1000)       NULL,
    DownloadedAt    datetime2(3)         NULL,
    ZipAttachmentId int                  NULL CONSTRAINT FK_AnafMessage_ZipAttachment REFERENCES core.Attachment (Id),
    HandedOverAt    datetime2(3)         NULL,
    Status          tinyint              NOT NULL CONSTRAINT DF_AnafMessage_Status DEFAULT (1)
                                         CONSTRAINT CK_AnafMessage_Status CHECK (Status BETWEEN 1 AND 4),
    CreatedAt       datetime2(3)         NOT NULL CONSTRAINT DF_AnafMessage_CreatedAt DEFAULT (sysutcdatetime())
);
CREATE UNIQUE INDEX UX_AnafMessage_AnafId ON intg.AnafMessage (ConnectionId, AnafId);
CREATE INDEX IX_AnafMessage_Company ON intg.AnafMessage (CompanyId, Kind, CreatedAtAnaf);
CREATE INDEX IX_AnafMessage_ZipAttachmentId ON intg.AnafMessage (ZipAttachmentId) WHERE ZipAttachmentId IS NOT NULL;

CREATE TABLE intg.AnafRequest (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AnafRequest PRIMARY KEY,
    RequestId           uniqueidentifier     NOT NULL,
    CompanyId           int                  NOT NULL CONSTRAINT FK_AnafRequest_Company REFERENCES core.Company (Id),
    Kind                tinyint              NOT NULL CONSTRAINT CK_AnafRequest_Kind CHECK (Kind BETWEEN 1 AND 7),
    SourceModule        varchar(30)          NOT NULL,
    SourceDocumentType  varchar(60)          NOT NULL,
    SourceDocumentId    bigint               NOT NULL,
    SourceAttempt       smallint             NOT NULL CONSTRAINT DF_AnafRequest_SourceAttempt DEFAULT (1),
    Endpoint            varchar(200)         NOT NULL,
    PayloadAttachmentId int                  NULL CONSTRAINT FK_AnafRequest_PayloadAttachment REFERENCES core.Attachment (Id),
    Status              tinyint              NOT NULL CONSTRAINT DF_AnafRequest_Status DEFAULT (1)
                                             CONSTRAINT CK_AnafRequest_Status CHECK (Status BETWEEN 1 AND 6),
    UploadIndex         bigint               NULL,
    Attempts            int                  NOT NULL CONSTRAINT DF_AnafRequest_Attempts DEFAULT (0),
    NextAttemptAt       datetime2(3)         NULL,
    LastError           nvarchar(2000)       NULL,
    ResponseMessageId   bigint               NULL CONSTRAINT FK_AnafRequest_ResponseMessage REFERENCES intg.AnafMessage (Id),
    CreatedAt           datetime2(3)         NOT NULL CONSTRAINT DF_AnafRequest_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int                  NOT NULL,
    ModifiedAt          datetime2(3)         NULL,
    RowVersion          rowversion           NOT NULL
);
CREATE UNIQUE INDEX UX_AnafRequest_RequestId ON intg.AnafRequest (RequestId);
CREATE INDEX IX_AnafRequest_Due ON intg.AnafRequest (Status, NextAttemptAt);
CREATE INDEX IX_AnafRequest_Source ON intg.AnafRequest (SourceModule, SourceDocumentType, SourceDocumentId);
CREATE INDEX IX_AnafRequest_CompanyId ON intg.AnafRequest (CompanyId);
CREATE INDEX IX_AnafRequest_PayloadAttachmentId ON intg.AnafRequest (PayloadAttachmentId) WHERE PayloadAttachmentId IS NOT NULL;
CREATE INDEX IX_AnafRequest_ResponseMessageId ON intg.AnafRequest (ResponseMessageId) WHERE ResponseMessageId IS NOT NULL;

-- Fiecare apel HTTP catre ANAF (4.2): fara token-uri, fara corpuri si fara parametri sensibili in cale; pastrat 90 de zile.
CREATE TABLE intg.AnafCallLog (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AnafCallLog PRIMARY KEY,
    At            datetime2(3)         NOT NULL,
    ConnectionId  int                  NULL,
    Service       varchar(30)          NOT NULL,
    Method        varchar(10)          NOT NULL,
    Path          varchar(400)         NOT NULL,
    StatusCode    int                  NULL,
    DurationMs    int                  NOT NULL,
    CorrelationId uniqueidentifier     NULL,
    Error         nvarchar(400)        NULL
);
CREATE INDEX IX_AnafCallLog_At ON intg.AnafCallLog (At);
