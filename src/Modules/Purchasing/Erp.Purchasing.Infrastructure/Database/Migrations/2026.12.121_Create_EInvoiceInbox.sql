-- Achizitii A5.4 (A5 3.1, 4.1; decizia 2): inbox-ul e-Factura, alimentat prin incarcarea manuala a XML-ului sau a arhivei descarcate din SPV. Un element pe index SPV si
-- firma (53402); XML-ul ramane pe element (fisierele Nucleu si PDF-ul vizual vin cu jobul 02.14). Elementele nu se sterg niciodata, doar se ignora cu motiv.

CREATE TABLE purch.EInvoiceInboxItem (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_EInvoiceInboxItem PRIMARY KEY,
    CompanyId          int               NOT NULL CONSTRAINT FK_EInvoiceInboxItem_Company REFERENCES core.Company (Id),
    SpvIndexNo         nvarchar(40)      NOT NULL,
    SupplierFiscalCode nvarchar(30)      NULL,
    SupplierName       nvarchar(200)     NULL,
    PartnerId          int               NULL CONSTRAINT FK_EInvoiceInboxItem_Partner REFERENCES core.Partner (Id),
    InvoiceNo          nvarchar(40)      NOT NULL,
    IssueDate          date              NOT NULL,
    DueDate            date              NULL,
    InvoiceTypeCode    char(3)           NOT NULL,
    CurrencyCode       char(3)           NOT NULL,
    NetAmount          decimal(19,4)     NOT NULL,
    VatAmount          decimal(19,4)     NOT NULL,
    TotalAmount        decimal(19,4)     NOT NULL,
    OrderReference     nvarchar(60)      NULL,
    DespatchReference  nvarchar(60)      NULL,
    BillingReference   nvarchar(60)      NULL,
    XmlContent         nvarchar(max)     NOT NULL,
    [Status]           tinyint           NOT NULL CONSTRAINT DF_EInvoiceInboxItem_Status DEFAULT (1),
    StatusReason       nvarchar(500)     NULL,
    InvoiceId          bigint            NULL CONSTRAINT FK_EInvoiceInboxItem_Invoice REFERENCES purch.SupplierInvoice (Id),
    ReceivedAt         datetime2(3)      NOT NULL CONSTRAINT DF_EInvoiceInboxItem_ReceivedAt DEFAULT (sysutcdatetime()),
    AssignedUserId     int               NULL CONSTRAINT FK_EInvoiceInboxItem_Assigned REFERENCES core.[User] (Id),
    CreatedBy          int               NOT NULL,
    ModifiedAt         datetime2(3)      NULL,
    ModifiedBy         int               NULL,
    RowVersion         rowversion        NOT NULL,
    CONSTRAINT CK_EInvoiceInboxItem_Status CHECK ([Status] IN (1, 2, 3, 4, 8, 9)),
    CONSTRAINT CK_EInvoiceInboxItem_Registered CHECK (([Status] = 4 AND InvoiceId IS NOT NULL) OR ([Status] <> 4 AND InvoiceId IS NULL)),
    CONSTRAINT CK_EInvoiceInboxItem_Reason CHECK ([Status] NOT IN (8, 9) OR StatusReason IS NOT NULL)
);
GO
CREATE UNIQUE INDEX UX_EInvoiceInboxItem_Index ON purch.EInvoiceInboxItem (CompanyId, SpvIndexNo);
CREATE INDEX IX_EInvoiceInboxItem_Status ON purch.EInvoiceInboxItem (CompanyId, [Status], ReceivedAt) INCLUDE (PartnerId, TotalAmount);
GO

-- Linia: ce a trimis furnizorul si rezultatul potrivirii (A1 4.3: pasul si increderea), cu sursa propusa (linia de NIR sau de comanda).
CREATE TABLE purch.EInvoiceInboxLine (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_EInvoiceInboxLine PRIMARY KEY,
    ItemId           bigint            NOT NULL CONSTRAINT FK_EInvoiceInboxLine_Item REFERENCES purch.EInvoiceInboxItem (Id),
    LineNumber       smallint          NOT NULL,
    SellerItemCode   nvarchar(100)     NULL,
    BuyerItemCode    nvarchar(100)     NULL,
    Gtin             nvarchar(20)      NULL,
    Name             nvarchar(400)     NOT NULL,
    UneceCode        nvarchar(10)      NULL,
    Qty              decimal(19,6)     NOT NULL,
    UnitPrice        decimal(19,6)     NOT NULL,
    NetAmount        decimal(19,4)     NOT NULL,
    VatCategory      varchar(4)        NOT NULL,
    VatRatePct       decimal(9,4)      NOT NULL,
    ItemVariantId    int               NULL CONSTRAINT FK_EInvoiceInboxLine_Variant REFERENCES core.ItemVariant (Id),
    UomId            int               NULL CONSTRAINT FK_EInvoiceInboxLine_Uom REFERENCES core.UnitOfMeasure (Id),
    MatchStep        tinyint           NULL,
    Confidence       tinyint           NOT NULL CONSTRAINT DF_EInvoiceInboxLine_Confidence DEFAULT (0),
    SourceLineType   varchar(40)       NULL,
    SourceDocumentId bigint            NULL,
    SourceLineId     bigint            NULL,
    CONSTRAINT UQ_EInvoiceInboxLine_LineNo UNIQUE (ItemId, LineNumber),
    CONSTRAINT CK_EInvoiceInboxLine_Confidence CHECK (Confidence IN (0, 1, 2)),
    CONSTRAINT CK_EInvoiceInboxLine_Source CHECK ((SourceLineType IS NULL AND SourceLineId IS NULL AND SourceDocumentId IS NULL)
        OR (SourceLineType IS NOT NULL AND SourceLineId IS NOT NULL AND SourceDocumentId IS NOT NULL))
);
GO
