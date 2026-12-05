-- Vanzari V5.3 (02.03, V5 3.7, 7): incarcarile e-Factura ale facturii emise. Fiecare incercare pastreaza XML-ul UBL CIUS-RO generat, indexul de incarcare
-- SPV, raspunsul ANAF (id-ul de descarcare si XML-ul semnat, sau mesajele de respingere) si ora. O factura respinsa se retrimite ca incercare noua, cu acelasi
-- numar si aceeasi data; incercarile vechi raman in istoric. Cererile sunt idempotente pe (InvoiceId, Attempt).

-- Status: 1 Generat (de incarcat) · 2 Trimis (are index, se asteapta raspunsul) · 3 Validat · 4 Respins · 5 Eroare de transmitere.
CREATE TABLE sales.EInvoiceSubmission (
    Id          bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_EInvoiceSubmission PRIMARY KEY,
    CompanyId   int            NOT NULL CONSTRAINT FK_EIS_Company REFERENCES core.Company (Id),
    InvoiceId   bigint         NOT NULL CONSTRAINT FK_EIS_Invoice REFERENCES sales.SalesInvoice (Id),
    Attempt     smallint       NOT NULL,
    [Status]    tinyint        NOT NULL,
    XmlContent  nvarchar(max)  NOT NULL,
    UploadIndex bigint         NULL,
    DownloadId  bigint         NULL,
    SignedXml   nvarchar(max)  NULL,
    Messages    nvarchar(max)  NULL,       -- JSON: mesajele ANAF (respingere) sau eroarea de transmitere
    CreatedAt   datetime2(3)   NOT NULL CONSTRAINT DF_EIS_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy   int            NOT NULL,
    SentAt      datetime2(0)   NULL,
    RespondedAt datetime2(0)   NULL,
    CONSTRAINT UQ_EIS_Attempt UNIQUE (InvoiceId, Attempt),
    CONSTRAINT CK_EIS_Status CHECK ([Status] BETWEEN 1 AND 5),
    CONSTRAINT CK_EIS_Messages CHECK (Messages IS NULL OR ISJSON(Messages) = 1)
);
CREATE UNIQUE INDEX UX_EIS_UploadIndex ON sales.EInvoiceSubmission (UploadIndex) WHERE UploadIndex IS NOT NULL;
CREATE INDEX IX_EIS_Status ON sales.EInvoiceSubmission ([Status], CreatedAt);
GO
