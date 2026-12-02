-- Achizitii A5.1 (02.04, A5 3.2–3.5, 7): factura de furnizor si nota de credit in acelasi tabel (DocKind), cu liniile, totalurile pe cota de TVA si scadentele;
-- setarile A5 pe randul de setari al firmei. Repartizarile, potrivirea si inbox-ul e-Factura vin cu A5.2 si A5.4.
-- SupplierDocKey: numarul furnizorului fara spatii si separatori (- / .), cu majuscule (regula 2), comparat binar (SQL-21); dublura e pe furnizor, tip si an fiscal (53401).
-- WarehouseId si ReceiptId: gestiunea si NIR-ul facturii cu receptie (FF-REC); gestiunea fara cheie straina (schema inv e a Stocurilor).

CREATE TABLE purch.SupplierInvoice (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierInvoice PRIMARY KEY,
    CompanyId           int               NOT NULL CONSTRAINT FK_SupplierInvoice_Company REFERENCES core.Company (Id),
    DocKind             tinyint           NOT NULL CONSTRAINT DF_SupplierInvoice_DocKind DEFAULT (1),
    Number              nvarchar(30)      NULL,
    TransactionTypeId   int               NOT NULL CONSTRAINT FK_SupplierInvoice_TransactionType REFERENCES core.TransactionType (Id),
    PartnerId           int               NOT NULL CONSTRAINT FK_SupplierInvoice_Partner REFERENCES core.Partner (Id),
    SupplierDocNo       nvarchar(40)      NOT NULL,
    SupplierDocKey      AS CONVERT(nvarchar(40), UPPER(REPLACE(REPLACE(REPLACE(REPLACE(SupplierDocNo, N' ', N''), N'-', N''), N'/', N''), N'.', N''))) PERSISTED,
    DocumentDate        date              NOT NULL,
    FiscalYear          AS CONVERT(smallint, YEAR(DocumentDate)) PERSISTED,
    ReceivedDate        date              NULL,
    AccountingDate      date              NOT NULL,
    CurrencyCode        char(3)           NOT NULL CONSTRAINT FK_SupplierInvoice_Currency REFERENCES core.Currency (Code),
    ExchangeRate        decimal(19,8)     NOT NULL CONSTRAINT DF_SupplierInvoice_ExchangeRate DEFAULT (1),
    ExchangeRateDate    date              NULL,
    IsVatOnCollection   bit               NOT NULL CONSTRAINT DF_SupplierInvoice_VatOnCollection DEFAULT (0),
    IsReverseCharge     bit               NOT NULL CONSTRAINT DF_SupplierInvoice_ReverseCharge DEFAULT (0),
    EInvoiceStatus      tinyint           NOT NULL CONSTRAINT DF_SupplierInvoice_EInvoiceStatus DEFAULT (5),
    EInvoiceIndexNo     nvarchar(40)      NULL,
    InboxItemId         bigint            NULL,
    ReversedInvoiceId   bigint            NULL CONSTRAINT FK_SupplierInvoice_Reversed REFERENCES purch.SupplierInvoice (Id),
    IsInternalReversal  bit               NOT NULL CONSTRAINT DF_SupplierInvoice_InternalReversal DEFAULT (0),
    MatchStatus         tinyint           NOT NULL CONSTRAINT DF_SupplierInvoice_MatchStatus DEFAULT (0),
    ApprovalStatus      tinyint           NOT NULL CONSTRAINT DF_SupplierInvoice_ApprovalStatus DEFAULT (0),
    PaymentBlockReason  tinyint           NULL,
    [Status]            tinyint           NOT NULL CONSTRAINT DF_SupplierInvoice_Status DEFAULT (1),
    NetAmount           decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierInvoice_NetAmount DEFAULT (0),
    VatAmount           decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierInvoice_VatAmount DEFAULT (0),
    TotalAmount         decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierInvoice_TotalAmount DEFAULT (0),
    NetAmountRon        decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierInvoice_NetAmountRon DEFAULT (0),
    VatAmountRon        decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierInvoice_VatAmountRon DEFAULT (0),
    TotalAmountRon      decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierInvoice_TotalAmountRon DEFAULT (0),
    SupplierTotalAmount decimal(19,4)     NULL,
    CostCenterId        int               NULL CONSTRAINT FK_SupplierInvoice_CostCenter REFERENCES core.DimensionValue (Id),
    ProjectId           int               NULL CONSTRAINT FK_SupplierInvoice_Project REFERENCES core.DimensionValue (Id),
    WarehouseId         int               NULL,
    ReceiptId           bigint            NULL CONSTRAINT FK_SupplierInvoice_Receipt REFERENCES purch.GoodsReceipt (Id),
    Notes               nvarchar(500)     NULL,
    ValidatedAt         datetime2(3)      NULL,
    ValidatedBy         int               NULL,
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_SupplierInvoice_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int               NOT NULL,
    ModifiedAt          datetime2(3)      NULL,
    ModifiedBy          int               NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT CK_SupplierInvoice_DocKind CHECK (DocKind IN (1, 2, 3)),
    CONSTRAINT CK_SupplierInvoice_Status CHECK ([Status] IN (1, 2, 3, 4, 9)),
    CONSTRAINT CK_SupplierInvoice_Numbered CHECK ([Status] IN (1, 2, 9) OR Number IS NOT NULL),
    CONSTRAINT CK_SupplierInvoice_Match CHECK (MatchStatus BETWEEN 0 AND 4),
    CONSTRAINT CK_SupplierInvoice_Approval CHECK (ApprovalStatus BETWEEN 0 AND 3),
    CONSTRAINT CK_SupplierInvoice_Block CHECK (PaymentBlockReason IS NULL OR PaymentBlockReason BETWEEN 1 AND 4),
    CONSTRAINT CK_SupplierInvoice_EInvoice CHECK (EInvoiceStatus IN (0, 4, 5)),
    CONSTRAINT CK_SupplierInvoice_Rate CHECK (ExchangeRate > 0),
    CONSTRAINT CK_SupplierInvoice_Dates CHECK (AccountingDate >= DocumentDate)
);
GO
CREATE UNIQUE INDEX UX_SupplierInvoice_Number ON purch.SupplierInvoice (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE UNIQUE INDEX UX_SupplierInvoice_SupplierDoc ON purch.SupplierInvoice (CompanyId, PartnerId, SupplierDocKey, DocKind, FiscalYear)
    WHERE [Status] <> 9 AND IsInternalReversal = 0;
CREATE INDEX IX_SupplierInvoice_Status ON purch.SupplierInvoice (CompanyId, [Status], DocumentDate) INCLUDE (PartnerId, TotalAmountRon, MatchStatus);
CREATE INDEX IX_SupplierInvoice_Partner ON purch.SupplierInvoice (PartnerId, DocumentDate);
GO

-- LineKind (regula 3): 1 marfa (prin 408) · 2 serviciu sau cheltuiala · 3 cost de achizitie (A6) · 4 regularizare de avans · 5 garantie SGR. Sursa liniei (linia NIR-ului sau a
-- comenzii) e pastrata pentru potrivire si contare; ReceiptVatAmountRon = TVA-ul pe care NIR-ul l-a pus pe 4428 pentru cantitatea facturata (se muta pe 4426 la contare).
CREATE TABLE purch.SupplierInvoiceLine (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierInvoiceLine PRIMARY KEY,
    InvoiceId           bigint            NOT NULL CONSTRAINT FK_SupplierInvoiceLine_Invoice REFERENCES purch.SupplierInvoice (Id),
    LineNumber          smallint          NOT NULL,
    LineKind            tinyint           NOT NULL,
    ItemVariantId       int               NOT NULL CONSTRAINT FK_SupplierInvoiceLine_Variant REFERENCES core.ItemVariant (Id),
    UomId               int               NOT NULL CONSTRAINT FK_SupplierInvoiceLine_Uom REFERENCES core.UnitOfMeasure (Id),
    UomFactor           decimal(19,6)     NOT NULL,
    Qty                 decimal(19,6)     NOT NULL,
    QtyBase             decimal(19,6)     NOT NULL,
    UnitPrice           decimal(19,6)     NOT NULL,
    DiscountPct         decimal(9,4)      NOT NULL CONSTRAINT DF_SupplierInvoiceLine_Discount DEFAULT (0),
    NetAmount           decimal(19,4)     NOT NULL,
    NetAmountRon        decimal(19,4)     NOT NULL,
    VatRateId           int               NOT NULL CONSTRAINT FK_SupplierInvoiceLine_VatRate REFERENCES core.VatRate (Id),
    VatOperationType    varchar(10)       NOT NULL,
    DeductiblePct       decimal(5,2)      NOT NULL CONSTRAINT DF_SupplierInvoiceLine_Deductible DEFAULT (100),
    VatAmount           decimal(19,4)     NOT NULL,
    VatAmountRon        decimal(19,4)     NOT NULL,
    ReceiptVatAmountRon decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierInvoiceLine_ReceiptVat DEFAULT (0),
    CostCenterId        int               NULL CONSTRAINT FK_SupplierInvoiceLine_CostCenter REFERENCES core.DimensionValue (Id),
    ProjectId           int               NULL CONSTRAINT FK_SupplierInvoiceLine_Project REFERENCES core.DimensionValue (Id),
    SourceDocumentType  varchar(40)       NULL,
    SourceDocumentId    bigint            NULL,
    SourceLineId        bigint            NULL,
    Notes               nvarchar(500)     NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT UQ_SupplierInvoiceLine_LineNo UNIQUE (InvoiceId, LineNumber),
    CONSTRAINT CK_SupplierInvoiceLine_Kind CHECK (LineKind BETWEEN 1 AND 5),
    CONSTRAINT CK_SupplierInvoiceLine_Factor CHECK (UomFactor > 0),
    CONSTRAINT CK_SupplierInvoiceLine_Price CHECK (UnitPrice >= 0 AND DiscountPct BETWEEN 0 AND 100),
    CONSTRAINT CK_SupplierInvoiceLine_Deductible CHECK (DeductiblePct BETWEEN 0 AND 100),
    CONSTRAINT CK_SupplierInvoiceLine_Source CHECK ((SourceDocumentType IS NULL AND SourceLineId IS NULL) OR (SourceDocumentType IS NOT NULL AND SourceLineId IS NOT NULL))
);
GO
CREATE INDEX IX_SupplierInvoiceLine_Variant ON purch.SupplierInvoiceLine (ItemVariantId) INCLUDE (InvoiceId, QtyBase, NetAmountRon);
CREATE INDEX IX_SupplierInvoiceLine_Source ON purch.SupplierInvoiceLine (SourceDocumentType, SourceLineId) INCLUDE (InvoiceId, QtyBase) WHERE SourceLineId IS NOT NULL;
GO

-- Totalurile pe cota (EN 16931, A5 4.7): baza, TVA-ul calculat si TVA-ul de pe documentul furnizorului; TVA-ul inregistrat e cel al furnizorului, in toleranta (53406).
CREATE TABLE purch.SupplierInvoiceVat (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierInvoiceVat PRIMARY KEY,
    InvoiceId        bigint            NOT NULL CONSTRAINT FK_SupplierInvoiceVat_Invoice REFERENCES purch.SupplierInvoice (Id),
    VatRateId        int               NOT NULL CONSTRAINT FK_SupplierInvoiceVat_VatRate REFERENCES core.VatRate (Id),
    VatOperationType varchar(10)       NOT NULL,
    BaseAmount       decimal(19,4)     NOT NULL,
    VatCalculated    decimal(19,4)     NOT NULL,
    VatDocument      decimal(19,4)     NULL,
    VatAmount        decimal(19,4)     NOT NULL,
    CONSTRAINT UQ_SupplierInvoiceVat UNIQUE (InvoiceId, VatRateId, VatOperationType)
);
GO

CREATE TABLE purch.SupplierInvoiceSchedule (
    Id        bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierInvoiceSchedule PRIMARY KEY,
    InvoiceId bigint            NOT NULL CONSTRAINT FK_SupplierInvoiceSchedule_Invoice REFERENCES purch.SupplierInvoice (Id),
    Seq       smallint          NOT NULL,
    DueDate   date              NOT NULL,
    Amount    decimal(19,4)     NOT NULL,
    CONSTRAINT UQ_SupplierInvoiceSchedule UNIQUE (InvoiceId, Seq)
);
GO

-- Setarile A5 (A5 3.5).
ALTER TABLE purch.PurchaseSettings ADD
    InvoiceApprovalWithoutOrderAboveRon decimal(19,4) NOT NULL CONSTRAINT DF_PurchaseSettings_InvoiceApprovalAbove DEFAULT (5000),
    PaymentBlockOnDifferences           bit           NOT NULL CONSTRAINT DF_PurchaseSettings_PaymentBlock DEFAULT (1),
    DomesticEInvoiceRequired            tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_DomesticEInvoice DEFAULT (1),
    VatRoundingToleranceRon             decimal(19,4) NOT NULL CONSTRAINT DF_PurchaseSettings_VatRounding DEFAULT (1),
    GoodsInTransitReclass               bit           NOT NULL CONSTRAINT DF_PurchaseSettings_GoodsInTransit DEFAULT (1),
    InboxAssignment                     tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_InboxAssignment DEFAULT (1),
    RegistrationDeadlineDays            tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_RegistrationDeadline DEFAULT (5);
GO
ALTER TABLE purch.PurchaseSettings ADD CONSTRAINT CK_PurchaseSettings_A5 CHECK (InvoiceApprovalWithoutOrderAboveRon >= 0 AND DomesticEInvoiceRequired IN (0, 1, 2)
    AND VatRoundingToleranceRon >= 0 AND InboxAssignment IN (1, 2, 3));
GO
