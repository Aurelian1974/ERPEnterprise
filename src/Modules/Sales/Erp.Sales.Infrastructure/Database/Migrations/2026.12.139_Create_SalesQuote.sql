-- Vanzari V3.1 (02.03, V3 3.1–3.3, 3.7, 3.12): oferta catre client (antetul, liniile cu alternative si optionale, livrarile cerute), reviziile si
-- trimiterile comune documentelor de vanzare (doar adaugare, SP-21) si setarile ofertelor. Numarul se aloca la prima iesire din ciorna (seria OV).
-- Gestiunea e a Stocurilor: fara cheie straina intre module (se verifica prin IWarehouseLookup). Totalurile le calculeaza aplicatia (SP-13).

ALTER TABLE sales.SalesSettings ADD
    QuoteMaxValidityDays    smallint NOT NULL CONSTRAINT DF_SalesSettings_QuoteMaxValidity DEFAULT (90),
    QuoteSendOnApproval     bit      NOT NULL CONSTRAINT DF_SalesSettings_QuoteSendOnApproval DEFAULT (1),
    QuoteFollowUpDays       smallint NOT NULL CONSTRAINT DF_SalesSettings_QuoteFollowUp DEFAULT (7),
    QuoteExpiryReminderDays smallint NOT NULL CONSTRAINT DF_SalesSettings_QuoteExpiryReminder DEFAULT (5);
GO

-- QuoteKind: 1 Standard · 2 Cadru. RfqSource: 1 Email · 2 Telefon · 3 Vizita · 4 Licitatie publica · 5 Portal B2B.
-- Status: 1 Ciorna · 2 De aprobat · 5 Aprobata · 6 Trimisa · 7 Acceptata · 4 Inchisa · 10 Pierduta · 11 Expirata · 9 Anulata.
CREATE TABLE sales.SalesQuote (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesQuote PRIMARY KEY,
    CompanyId              int            NOT NULL CONSTRAINT FK_SalesQuote_Company REFERENCES core.Company (Id),
    TransactionTypeId      int            NOT NULL CONSTRAINT FK_SalesQuote_Tt REFERENCES core.TransactionType (Id),
    Number                 nvarchar(30)   NULL,
    DocDate                date           NOT NULL,
    QuoteKind              tinyint        NOT NULL CONSTRAINT DF_SalesQuote_Kind DEFAULT (1),
    PartnerId              int            NOT NULL CONSTRAINT FK_SalesQuote_Partner REFERENCES core.Partner (Id),
    ContactId              int            NULL     CONSTRAINT FK_SalesQuote_Contact REFERENCES core.PartnerContact (Id),
    QuoteEmail             nvarchar(254)  NULL,
    DeliveryPointId        int            NULL     CONSTRAINT FK_SalesQuote_DeliveryPoint REFERENCES sales.CustomerDeliveryPoint (Id),
    SalesAgentId           int            NULL     CONSTRAINT FK_SalesQuote_Agent REFERENCES sales.SalesAgent (Id),
    SalesChannelId         int            NULL     CONSTRAINT FK_SalesQuote_Channel REFERENCES sales.SalesChannel (Id),
    CustomerRfqRef         nvarchar(50)   NULL,
    CustomerRfqDate        date           NULL,
    RfqSource              tinyint        NULL,
    CurrencyCode           char(3)        NOT NULL CONSTRAINT FK_SalesQuote_Currency REFERENCES core.Currency (Code),
    PriceListId            int            NULL     CONSTRAINT FK_SalesQuote_PriceList REFERENCES sales.PriceList (Id),
    PriceDate              date           NOT NULL,
    PaymentTermDays        smallint       NOT NULL,
    PaymentMethodId        int            NULL     CONSTRAINT FK_SalesQuote_PaymentMethod REFERENCES core.PaymentMethod (Id),
    ShippingMethodId       int            NULL     CONSTRAINT FK_SalesQuote_Shipping REFERENCES sales.ShippingMethod (Id),
    Incoterm               char(3)        NULL,
    IncotermPlace          nvarchar(100)  NULL,
    WarehouseId            int            NULL,
    RequestedDate          date           NULL,
    ValidUntil             date           NOT NULL,
    TentativeReserve       bit            NOT NULL CONSTRAINT DF_SalesQuote_Tentative DEFAULT (0),
    [Status]               tinyint        NOT NULL CONSTRAINT DF_SalesQuote_Status DEFAULT (1),
    Revision               smallint       NOT NULL CONSTRAINT DF_SalesQuote_Revision DEFAULT (0),
    ListAmount             decimal(19,4)  NOT NULL CONSTRAINT DF_SalesQuote_List DEFAULT (0),
    DiscountAmount         decimal(19,4)  NOT NULL CONSTRAINT DF_SalesQuote_Disc DEFAULT (0),
    NetAmount              decimal(19,4)  NOT NULL CONSTRAINT DF_SalesQuote_Net DEFAULT (0),
    VatAmount              decimal(19,4)  NOT NULL CONSTRAINT DF_SalesQuote_Vat DEFAULT (0),
    TotalAmount            decimal(19,4)  NOT NULL CONSTRAINT DF_SalesQuote_Total DEFAULT (0),
    NetAmountRon           decimal(19,4)  NOT NULL CONSTRAINT DF_SalesQuote_NetRon DEFAULT (0),
    MaxNetAmount           decimal(19,4)  NOT NULL CONSTRAINT DF_SalesQuote_Max DEFAULT (0),
    MaxNetAmountRon        decimal(19,4)  NOT NULL CONSTRAINT DF_SalesQuote_MaxRon DEFAULT (0),
    ApprovedNetAmountRon   decimal(19,4)  NULL,
    RequiredLevel          tinyint        NULL,
    CurrentLevel           tinyint        NULL,
    SubmittedAt            datetime2(3)   NULL,
    SubmittedBy            int            NULL,
    ApprovedAt             datetime2(3)   NULL,
    ApprovedBy             int            NULL,
    SentAt                 datetime2(3)   NULL,
    SentBy                 int            NULL,
    AcceptedAt             date           NULL,
    AcceptedByContact      nvarchar(150)  NULL,
    AcceptanceRef          nvarchar(50)   NULL,
    AcceptanceAttachmentId int            NULL     CONSTRAINT FK_SalesQuote_AcceptanceAttachment REFERENCES core.Attachment (Id),
    AcceptanceRecordedBy   int            NULL,
    LostAt                 datetime2(3)   NULL,
    LostReasonId           int            NULL     CONSTRAINT FK_SalesQuote_LostReason REFERENCES sales.ReasonCode (Id),
    CompetitorName         nvarchar(150)  NULL,
    CompetitorPriceNote    nvarchar(500)  NULL,
    ExpiredAt              datetime2(3)   NULL,
    ClosedAt               datetime2(3)   NULL,
    CancelledAt            datetime2(3)   NULL,
    CancelReasonId         int            NULL     CONSTRAINT FK_SalesQuote_CancelReason REFERENCES sales.ReasonCode (Id),
    CancelNote             nvarchar(500)  NULL,
    NextFollowUpDate       date           NULL,
    NoteToCustomer         nvarchar(2000) NULL,
    InternalNote           nvarchar(2000) NULL,
    OpportunityId          bigint         NULL,
    CreatedAt              datetime2(3)   NOT NULL CONSTRAINT DF_SalesQuote_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy              int            NOT NULL,
    ModifiedAt             datetime2(3)   NULL,
    ModifiedBy             int            NULL,
    RowVersion             rowversion     NOT NULL,
    CONSTRAINT CK_SalesQuote_Kind CHECK (QuoteKind IN (1, 2)),
    CONSTRAINT CK_SalesQuote_Status CHECK ([Status] IN (1, 2, 4, 5, 6, 7, 9, 10, 11)),
    CONSTRAINT CK_SalesQuote_Rfq CHECK (RfqSource IS NULL OR RfqSource BETWEEN 1 AND 5),
    CONSTRAINT CK_SalesQuote_Valid CHECK (ValidUntil >= DocDate),
    CONSTRAINT CK_SalesQuote_TentativeKind CHECK (TentativeReserve = 0 OR QuoteKind = 1)
);
CREATE UNIQUE INDEX UX_SalesQuote_Number ON sales.SalesQuote (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_SalesQuote_Status ON sales.SalesQuote (CompanyId, [Status], ValidUntil);
CREATE INDEX IX_SalesQuote_Partner ON sales.SalesQuote (CompanyId, PartnerId, DocDate DESC);
CREATE INDEX IX_SalesQuote_Agent ON sales.SalesQuote (CompanyId, SalesAgentId, [Status]);
CREATE INDEX IX_SalesQuote_Opportunity ON sales.SalesQuote (OpportunityId) WHERE OpportunityId IS NOT NULL;
GO

-- LineKind: 1 Articol · 2 Text. Alternativele au aceeasi litera de grup (una principala, singura in total); linia optionala e in afara totalului.
CREATE TABLE sales.SalesQuoteLine (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesQuoteLine PRIMARY KEY,
    QuoteId            bigint         NOT NULL CONSTRAINT FK_SalesQuoteLine_Quote REFERENCES sales.SalesQuote (Id),
    [LineNo]             smallint       NOT NULL,
    LineKind           tinyint        NOT NULL CONSTRAINT DF_SalesQuoteLine_Kind DEFAULT (1),
    ItemVariantId      int            NULL     CONSTRAINT FK_SalesQuoteLine_Variant REFERENCES core.ItemVariant (Id),
    UomId              int            NULL     CONSTRAINT FK_SalesQuoteLine_Uom REFERENCES core.UnitOfMeasure (Id),
    Qty                decimal(19,6)  NULL,
    QtyBase            decimal(19,6)  NULL,
    [Description]      nvarchar(1000) NULL,
    AlternativeGroup   nvarchar(2)    NULL,
    IsPrincipal        bit            NOT NULL CONSTRAINT DF_SalesQuoteLine_Principal DEFAULT (1),
    IsOptional         bit            NOT NULL CONSTRAINT DF_SalesQuoteLine_Optional DEFAULT (0),
    ListPrice          decimal(19,6)  NULL,
    PriceListId        int            NULL,
    PriceListLineId    bigint         NULL,
    UnitPrice          decimal(19,6)  NULL,
    ManualDiscountPct  decimal(9,4)   NOT NULL CONSTRAINT DF_SalesQuoteLine_Discount DEFAULT (0),
    IsPriceOverridden  bit            NOT NULL CONSTRAINT DF_SalesQuoteLine_Override DEFAULT (0),
    VatRateId          int            NULL     CONSTRAINT FK_SalesQuoteLine_Vat REFERENCES core.VatRate (Id),
    VatPercent         decimal(9,4)   NULL,
    NetAmount          decimal(19,4)  NOT NULL CONSTRAINT DF_SalesQuoteLine_Net DEFAULT (0),
    VatAmount          decimal(19,4)  NOT NULL CONSTRAINT DF_SalesQuoteLine_VatAmt DEFAULT (0),
    UnitCostRon        decimal(19,6)  NULL,
    MarginPct          decimal(9,4)   NULL,
    ParentLineId       bigint         NULL     CONSTRAINT FK_SalesQuoteLine_Parent REFERENCES sales.SalesQuoteLine (Id),
    CustomerItemCode   nvarchar(50)   NULL,
    LeadTimeText       nvarchar(200)  NULL,
    IsAccepted         bit            NULL,
    AcceptedQty        decimal(19,6)  NULL,
    CONSTRAINT UQ_SalesQuoteLine UNIQUE (QuoteId, [LineNo]),
    CONSTRAINT CK_SalesQuoteLine_Kind CHECK ((LineKind = 1 AND ItemVariantId IS NOT NULL AND UomId IS NOT NULL AND Qty > 0 AND QtyBase > 0)
                                          OR (LineKind = 2 AND ItemVariantId IS NULL AND Qty IS NULL AND [Description] IS NOT NULL)),
    CONSTRAINT CK_SalesQuoteLine_Accepted CHECK (AcceptedQty IS NULL OR AcceptedQty >= 0)
);
CREATE INDEX IX_SalesQuoteLine_Variant ON sales.SalesQuoteLine (ItemVariantId) INCLUDE (QuoteId) WHERE ItemVariantId IS NOT NULL;
GO

CREATE TABLE sales.SalesQuoteSchedule (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesQuoteSchedule PRIMARY KEY,
    LineId        bigint        NOT NULL CONSTRAINT FK_SalesQuoteSchedule_Line REFERENCES sales.SalesQuoteLine (Id),
    Seq           smallint      NOT NULL,
    RequestedDate date          NOT NULL,
    Qty           decimal(19,6) NOT NULL,
    CONSTRAINT UQ_SalesQuoteSchedule UNIQUE (LineId, Seq),
    CONSTRAINT CK_SalesQuoteSchedule_Qty CHECK (Qty > 0)
);
GO

-- Reviziile documentelor de vanzare (V3 3.7): DocumentType = SalesDocumentType (1 oferta, 2 comanda); instantaneul versiunii inlocuite (SQL-10).
CREATE TABLE sales.SalesDocumentRevision (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesDocumentRevision PRIMARY KEY,
    CompanyId          int           NOT NULL CONSTRAINT FK_SalesDocumentRevision_Company REFERENCES core.Company (Id),
    DocumentType       tinyint       NOT NULL,
    DocumentId         bigint        NOT NULL,
    Revision           smallint      NOT NULL,
    ChangedAt          datetime2(3)  NOT NULL CONSTRAINT DF_SalesDocumentRevision_ChangedAt DEFAULT (sysutcdatetime()),
    ChangedBy          int           NOT NULL,
    Reason             nvarchar(500) NOT NULL,
    SnapshotJson       nvarchar(max) NOT NULL,
    NetAmountRonBefore decimal(19,4) NOT NULL,
    NetAmountRonAfter  decimal(19,4) NOT NULL,
    RequiredReapproval bit           NOT NULL CONSTRAINT DF_SalesDocumentRevision_Reapproval DEFAULT (0),
    CONSTRAINT UQ_SalesDocumentRevision UNIQUE (DocumentType, DocumentId, Revision),
    CONSTRAINT CK_SalesDocumentRevision_Json CHECK (ISJSON(SnapshotJson) = 1)
);
GO
CREATE TRIGGER sales.TR_SalesDocumentRevision_AppendOnly ON sales.SalesDocumentRevision
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    THROW 52019, N'Reviziile documentelor de vânzare se completează doar prin adăugare.', 1;
END;
GO

-- Trimiterile (V3 3.7): Channel 1 Email · 2 EDI · 3 Tiparit sau predat manual; PDF-ul exact trimis ramane atasat.
CREATE TABLE sales.SalesDocumentSend (
    Id           bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesDocumentSend PRIMARY KEY,
    CompanyId    int           NOT NULL CONSTRAINT FK_SalesDocumentSend_Company REFERENCES core.Company (Id),
    DocumentType tinyint       NOT NULL,
    DocumentId   bigint        NOT NULL,
    Revision     smallint      NOT NULL,
    Channel      tinyint       NOT NULL,
    Recipient    nvarchar(254) NULL,
    SentAt       datetime2(3)  NOT NULL CONSTRAINT DF_SalesDocumentSend_SentAt DEFAULT (sysutcdatetime()),
    SentBy       int           NOT NULL,
    AttachmentId int           NULL     CONSTRAINT FK_SalesDocumentSend_Attachment REFERENCES core.Attachment (Id),
    CONSTRAINT CK_SalesDocumentSend_Channel CHECK (Channel IN (1, 2, 3))
);
CREATE INDEX IX_SalesDocumentSend_Document ON sales.SalesDocumentSend (DocumentType, DocumentId, SentAt DESC);
GO
CREATE TRIGGER sales.TR_SalesDocumentSend_AppendOnly ON sales.SalesDocumentSend
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    THROW 52019, N'Trimiterile documentelor de vânzare se completează doar prin adăugare.', 1;
END;
GO
