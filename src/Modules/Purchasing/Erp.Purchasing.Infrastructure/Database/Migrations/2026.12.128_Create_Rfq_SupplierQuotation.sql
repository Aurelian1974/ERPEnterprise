-- Achizitii A2.3 (02.04, A2 3.4, 3.5, 3.5.1): cererea de oferta (seria CO) cu liniile si furnizorii invitati, oferta furnizorului (seria interna OF) cu
-- versiunile si liniile ei (praguri, alternative), atribuirea pe linie ca instantaneu. Numerele se aloca la trimitere, respectiv la inregistrare.

-- Status: 1 Ciorna, 3 Trimisa, 5 Atribuita, 4 Inchisa, 9 Anulata.
CREATE TABLE purch.Rfq (
    Id                   bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Rfq PRIMARY KEY,
    CompanyId            int               NOT NULL CONSTRAINT FK_Rfq_Company REFERENCES core.Company (Id),
    Number               nvarchar(30)      NULL,
    DocDate              date              NOT NULL,
    TransactionTypeId    int               NOT NULL CONSTRAINT FK_Rfq_Transaction REFERENCES core.TransactionType (Id),
    BuyerUserId          int               NOT NULL CONSTRAINT FK_Rfq_Buyer REFERENCES core.[User] (Id),
    ResponseDueAt        date              NOT NULL,
    DeliveryWarehouseId  int               NULL,
    DeliveryDate         date              NULL,
    CurrencyCode         char(3)           NULL CONSTRAINT FK_Rfq_Currency REFERENCES core.Currency (Code),
    Incoterm             varchar(3)        NULL,
    MessageToSuppliers   nvarchar(2000)    NULL,
    [Language]           char(2)           NOT NULL CONSTRAINT DF_Rfq_Language DEFAULT ('ro'),
    EstimatedValueRon    decimal(19,4)     NOT NULL CONSTRAINT DF_Rfq_Value DEFAULT (0),
    [Status]             tinyint           NOT NULL CONSTRAINT DF_Rfq_Status DEFAULT (1),
    SentAt               datetime2(3)      NULL,
    AwardedAt            datetime2(3)      NULL,
    AwardedBy            int               NULL,
    CancelReason         nvarchar(500)     NULL,
    CreatedAt            datetime2(3)      NOT NULL CONSTRAINT DF_Rfq_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy            int               NOT NULL,
    ModifiedAt           datetime2(3)      NULL,
    ModifiedBy           int               NULL,
    RowVersion           rowversion        NOT NULL,
    CONSTRAINT CK_Rfq_Status CHECK ([Status] IN (1, 3, 4, 5, 9)),
    CONSTRAINT CK_Rfq_Language CHECK ([Language] IN ('ro', 'en')),
    CONSTRAINT CK_Rfq_Numbered CHECK ([Status] IN (1, 9) OR Number IS NOT NULL)
);
CREATE UNIQUE INDEX UX_Rfq_Number ON purch.Rfq (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_Rfq_Status ON purch.Rfq (CompanyId, [Status], ResponseDueAt);
GO

CREATE TABLE purch.RfqLine (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_RfqLine PRIMARY KEY,
    RfqId                  bigint            NOT NULL CONSTRAINT FK_RfqLine_Rfq REFERENCES purch.Rfq (Id),
    LineNumber             smallint          NOT NULL,
    ItemVariantId          int               NULL CONSTRAINT FK_RfqLine_Variant REFERENCES core.ItemVariant (Id),
    Description            nvarchar(300)     NULL,
    UomId                  int               NOT NULL CONSTRAINT FK_RfqLine_Uom REFERENCES core.UnitOfMeasure (Id),
    UomFactor              decimal(19,6)     NOT NULL CONSTRAINT DF_RfqLine_UomFactor DEFAULT (1),
    Qty                    decimal(19,6)     NOT NULL,
    NeededBy               date              NULL,
    Specification          nvarchar(1000)    NULL,
    NeedLineId             bigint            NULL CONSTRAINT FK_RfqLine_NeedLine REFERENCES purch.PurchaseNeedLine (Id),
    EstimatedUnitPriceRon  decimal(19,6)     NULL,
    RowVersion             rowversion        NOT NULL,
    CONSTRAINT UQ_RfqLine_LineNumber UNIQUE (RfqId, LineNumber),
    CONSTRAINT CK_RfqLine_Identity CHECK (ItemVariantId IS NOT NULL OR Description IS NOT NULL),
    CONSTRAINT CK_RfqLine_Qty CHECK (Qty > 0 AND UomFactor > 0 AND (EstimatedUnitPriceRon IS NULL OR EstimatedUnitPriceRon >= 0))
);
GO

-- Status: 1 De trimis, 2 Trimisa, 3 Oferta primita, 4 A refuzat, 5 Fara raspuns (la termen).
CREATE TABLE purch.RfqSupplier (
    Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_RfqSupplier PRIMARY KEY,
    RfqId          bigint            NOT NULL CONSTRAINT FK_RfqSupplier_Rfq REFERENCES purch.Rfq (Id),
    PartnerId      int               NOT NULL CONSTRAINT FK_RfqSupplier_Partner REFERENCES core.Partner (Id),
    ContactEmail   nvarchar(200)     NULL,
    [Language]     char(2)           NOT NULL CONSTRAINT DF_RfqSupplier_Language DEFAULT ('ro'),
    [Status]       tinyint           NOT NULL CONSTRAINT DF_RfqSupplier_Status DEFAULT (1),
    SentAt         datetime2(3)      NULL,
    RespondedAt    datetime2(3)      NULL,
    DeclineReason  nvarchar(500)     NULL,
    QuotationId    bigint            NULL,
    CONSTRAINT UQ_RfqSupplier UNIQUE (RfqId, PartnerId),
    CONSTRAINT CK_RfqSupplier_Status CHECK ([Status] BETWEEN 1 AND 5),
    CONSTRAINT CK_RfqSupplier_Language CHECK ([Language] IN ('ro', 'en')),
    CONSTRAINT CK_RfqSupplier_Decline CHECK ([Status] <> 4 OR DeclineReason IS NOT NULL)
);
CREATE INDEX IX_RfqSupplier_Partner ON purch.RfqSupplier (PartnerId, [Status]);
GO

-- Status: 1 Ciorna, 3 Inregistrata, 5 Acceptata, 6 Respinsa, 4 Inchisa, 8 Inlocuita, 9 Anulata.
CREATE TABLE purch.SupplierQuotation (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierQuotation PRIMARY KEY,
    CompanyId          int               NOT NULL CONSTRAINT FK_SupplierQuotation_Company REFERENCES core.Company (Id),
    Number             nvarchar(30)      NULL,
    TransactionTypeId  int               NOT NULL CONSTRAINT FK_SupplierQuotation_Transaction REFERENCES core.TransactionType (Id),
    SupplierReference  nvarchar(60)      NULL,
    PartnerId          int               NOT NULL CONSTRAINT FK_SupplierQuotation_Partner REFERENCES core.Partner (Id),
    RfqId              bigint            NULL CONSTRAINT FK_SupplierQuotation_Rfq REFERENCES purch.Rfq (Id),
    [Version]          smallint          NOT NULL CONSTRAINT DF_SupplierQuotation_Version DEFAULT (1),
    QuoteDate          date              NOT NULL,
    ValidUntil         date              NOT NULL,
    CurrencyCode       char(3)           NOT NULL CONSTRAINT FK_SupplierQuotation_Currency REFERENCES core.Currency (Code),
    PaymentTermDays    smallint          NULL,
    LeadTimeDays       smallint          NULL,
    Incoterm           varchar(3)        NULL,
    IncotermPlace      nvarchar(100)     NULL,
    FreightAmount      decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierQuotation_Freight DEFAULT (0),
    MinOrderAmount     decimal(19,4)     NULL,
    Notes              nvarchar(1000)    NULL,
    Source             tinyint           NOT NULL CONSTRAINT DF_SupplierQuotation_Source DEFAULT (1),
    ReplacedById       bigint            NULL,
    [Status]           tinyint           NOT NULL CONSTRAINT DF_SupplierQuotation_Status DEFAULT (1),
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_SupplierQuotation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int               NOT NULL,
    ModifiedAt         datetime2(3)      NULL,
    ModifiedBy         int               NULL,
    RowVersion         rowversion        NOT NULL,
    CONSTRAINT CK_SupplierQuotation_Status CHECK ([Status] IN (1, 3, 4, 5, 6, 8, 9)),
    CONSTRAINT CK_SupplierQuotation_Source CHECK (Source IN (1, 2)),
    CONSTRAINT CK_SupplierQuotation_Values CHECK (FreightAmount >= 0 AND (MinOrderAmount IS NULL OR MinOrderAmount >= 0) AND ValidUntil >= QuoteDate
        AND (PaymentTermDays IS NULL OR PaymentTermDays >= 0) AND (LeadTimeDays IS NULL OR LeadTimeDays >= 0))
);
CREATE UNIQUE INDEX UX_SupplierQuotation_Number ON purch.SupplierQuotation (CompanyId, Number) WHERE Number IS NOT NULL;
-- Regula 7 (53112): o singura oferta activa a furnizorului la aceeasi cerere.
CREATE UNIQUE INDEX UX_SupplierQuotation_Active ON purch.SupplierQuotation (RfqId, PartnerId) WHERE [Status] IN (1, 3, 5) AND RfqId IS NOT NULL;
CREATE INDEX IX_SupplierQuotation_Partner ON purch.SupplierQuotation (CompanyId, PartnerId, QuoteDate);
GO

ALTER TABLE purch.RfqSupplier ADD CONSTRAINT FK_RfqSupplier_Quotation FOREIGN KEY (QuotationId) REFERENCES purch.SupplierQuotation (Id);
GO

-- Decision: 0 Nedecisa, 1 Acceptata, 2 Respinsa.
CREATE TABLE purch.SupplierQuotationLine (
    Id              bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierQuotationLine PRIMARY KEY,
    QuotationId     bigint            NOT NULL CONSTRAINT FK_SupplierQuotationLine_Quotation REFERENCES purch.SupplierQuotation (Id),
    LineNumber      smallint          NOT NULL,
    RfqLineId       bigint            NULL CONSTRAINT FK_SupplierQuotationLine_RfqLine REFERENCES purch.RfqLine (Id),
    ItemVariantId   int               NULL CONSTRAINT FK_SupplierQuotationLine_Variant REFERENCES core.ItemVariant (Id),
    Description     nvarchar(300)     NULL,
    UomId           int               NOT NULL CONSTRAINT FK_SupplierQuotationLine_Uom REFERENCES core.UnitOfMeasure (Id),
    UomFactor       decimal(19,6)     NOT NULL CONSTRAINT DF_SupplierQuotationLine_UomFactor DEFAULT (1),
    Qty             decimal(19,6)     NOT NULL,
    MinQty          decimal(19,6)     NOT NULL CONSTRAINT DF_SupplierQuotationLine_MinQty DEFAULT (0),
    UnitPrice       decimal(19,6)     NOT NULL,
    DiscountPct     decimal(9,4)      NOT NULL CONSTRAINT DF_SupplierQuotationLine_Discount DEFAULT (0),
    LeadTimeDays    smallint          NULL,
    IsAlternative   bit               NOT NULL CONSTRAINT DF_SupplierQuotationLine_Alternative DEFAULT (0),
    Notes           nvarchar(500)     NULL,
    Decision        tinyint           NOT NULL CONSTRAINT DF_SupplierQuotationLine_Decision DEFAULT (0),
    RowVersion      rowversion        NOT NULL,
    CONSTRAINT UQ_SupplierQuotationLine UNIQUE (QuotationId, LineNumber),
    CONSTRAINT CK_SupplierQuotationLine_Identity CHECK (ItemVariantId IS NOT NULL OR Description IS NOT NULL),
    CONSTRAINT CK_SupplierQuotationLine_Values CHECK (Qty > 0 AND MinQty >= 0 AND UnitPrice >= 0 AND DiscountPct BETWEEN 0 AND 100 AND UomFactor > 0
        AND Decision IN (0, 1, 2))
);
CREATE INDEX IX_SupplierQuotationLine_RfqLine ON purch.SupplierQuotationLine (RfqLineId);
GO

-- Atribuirea (3.5.1): instantaneul deciziei pe (linie de cerere, linie de oferta aleasa).
CREATE TABLE purch.RfqAward (
    Id                       bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_RfqAward PRIMARY KEY,
    RfqId                    bigint            NOT NULL CONSTRAINT FK_RfqAward_Rfq REFERENCES purch.Rfq (Id),
    RfqLineId                bigint            NOT NULL CONSTRAINT FK_RfqAward_RfqLine REFERENCES purch.RfqLine (Id),
    QuotationLineId          bigint            NOT NULL CONSTRAINT FK_RfqAward_QuotationLine REFERENCES purch.SupplierQuotationLine (Id),
    AwardedQty               decimal(19,6)     NOT NULL,
    ComparablePriceRon       decimal(19,6)     NOT NULL,
    BestComparablePriceRon   decimal(19,6)     NOT NULL,
    BestQuotationLineId      bigint            NOT NULL CONSTRAINT FK_RfqAward_BestLine REFERENCES purch.SupplierQuotationLine (Id),
    QuotesReceived           tinyint           NOT NULL,
    IsBest                   bit               NOT NULL,
    Reason                   nvarchar(500)     NULL,
    DecidedBy                int               NOT NULL CONSTRAINT FK_RfqAward_User REFERENCES core.[User] (Id),
    DecidedAt                datetime2(3)      NOT NULL CONSTRAINT DF_RfqAward_DecidedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT UQ_RfqAward UNIQUE (RfqLineId, QuotationLineId),
    CONSTRAINT CK_RfqAward_Qty CHECK (AwardedQty > 0)
);
CREATE INDEX IX_RfqAward_Rfq ON purch.RfqAward (RfqId);
GO
