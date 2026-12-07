-- 02.02 Contabilitate, C4.5b (RAMAS 1.33): generarea D406 in fundal si articolele facturilor. Cererea de generare (coada jobului din Worker)
-- retine starea (1 in coada, 2 in lucru, 3 gata, 4 esuata), progresul si etapa, numarul de segmente si eroarea; o singura cerere activa pe
-- declaratie. Liniile cu articole ale facturilor (din blocul de contare al modulului emitent) alimenteaza liniile facturilor si nomenclatorul
-- de produse din D406; facturile fara articole raman pe randurile registrului de TVA.
CREATE TABLE fin.TaxReturnGeneration (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TaxReturnGeneration PRIMARY KEY,
    CompanyId    int               NOT NULL CONSTRAINT FK_TaxReturnGeneration_Company REFERENCES core.Company (Id),
    ReturnId     int               NOT NULL CONSTRAINT FK_TaxReturnGeneration_Return REFERENCES fin.TaxReturn (Id) ON DELETE CASCADE,
    Status       tinyint           NOT NULL,
    Progress     tinyint           NOT NULL CONSTRAINT DF_TaxReturnGeneration_Progress DEFAULT (0),
    Stage        nvarchar(200)     NULL,
    Segments     int               NULL,
    Error        nvarchar(1000)    NULL,
    ReturnVersion binary(8)        NOT NULL,
    RequestedAt  datetime2(3)      NOT NULL CONSTRAINT DF_TaxReturnGeneration_RequestedAt DEFAULT (sysutcdatetime()),
    RequestedBy  int               NOT NULL,
    StartedAt    datetime2(3)      NULL,
    FinishedAt   datetime2(3)      NULL,
    CONSTRAINT CK_TaxReturnGeneration_Status CHECK (Status BETWEEN 1 AND 4),
    CONSTRAINT CK_TaxReturnGeneration_Progress CHECK (Progress BETWEEN 0 AND 100)
);
CREATE INDEX IX_TaxReturnGeneration_ReturnId ON fin.TaxReturnGeneration (ReturnId);
CREATE UNIQUE INDEX UX_TaxReturnGeneration_Active ON fin.TaxReturnGeneration (ReturnId) WHERE Status IN (1, 2);
CREATE INDEX IX_TaxReturnGeneration_Queued ON fin.TaxReturnGeneration (Status, Id) WHERE Status = 1;
CREATE INDEX IX_TaxReturnGeneration_CompanyId ON fin.TaxReturnGeneration (CompanyId);

CREATE TABLE fin.InvoiceItemLine (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InvoiceItemLine PRIMARY KEY,
    CompanyId           int               NOT NULL CONSTRAINT FK_InvoiceItemLine_Company REFERENCES core.Company (Id),
    SourceDocumentType  varchar(50)       NOT NULL,
    SourceDocumentId    bigint            NOT NULL,
    DocumentDate        date              NOT NULL,
    LineNumber          int               NOT NULL,
    ItemCode            nvarchar(50)      NULL,
    Description         nvarchar(500)     NOT NULL,
    Quantity            decimal(19,6)     NOT NULL,
    UomCode             nvarchar(20)      NOT NULL,
    UnitPrice           decimal(19,6)     NOT NULL,
    AmountRon           decimal(19,2)     NOT NULL,
    VatRateCode         nvarchar(10)      NULL,
    VatPercent          decimal(19,6)     NOT NULL,
    VatAmountRon        decimal(19,2)     NOT NULL,
    CONSTRAINT UQ_InvoiceItemLine_Document_Line UNIQUE (CompanyId, SourceDocumentType, SourceDocumentId, LineNumber)
);
CREATE INDEX IX_InvoiceItemLine_Company_Date ON fin.InvoiceItemLine (CompanyId, DocumentDate) INCLUDE (ItemCode, Description, UomCode);
