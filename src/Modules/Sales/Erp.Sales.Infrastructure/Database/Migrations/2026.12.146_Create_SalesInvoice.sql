-- Vanzari V5.1 (02.03, V5 3.1, 3.2, 3.4, 3.8, 3.10, 7): factura de vanzare (FV-AV din avize, FV-CV din comanda, FV-MAN fara sursa, FV-LIV cu avizul intern),
-- liniile cu sursa, categoria si cota de TVA, rezumatul TVA pe categorie si cota (BR-CO-17), scadentele, sabloanele de scadente in transe, setarile V5 si
-- legatura avizului intern cu factura. Numarul fiscal se aloca la validare (seria Sales.Invoice); seria se retine la validare (data nu inaintea ultimei
-- facturi din serie, 52503). Coloanele avansului, planului, consignatiei si e-Facturii exista deja (V5.2, V5.3), ca factura sa nu se mai schimbe.

-- InvoiceKind: 1 standard · 2 avans · 3 recurenta · 4 consignatie · 5 cu livrare. Status: 1 Ciorna · 3 Validata · 4 Incasata integral (F3) · 8 Stornata (V6)
-- · 9 Anulata (nefolosit: ciorna se sterge). EInvoiceStatus: 0 Nu se trimite · 1 De trimis · 2 Trimisa · 3 Validata · 4 Respinsa · 5 Eroare · 6 Intarziata.
CREATE TABLE sales.SalesInvoice (
    Id                        bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesInvoice PRIMARY KEY,
    CompanyId                 int            NOT NULL CONSTRAINT FK_SI_Company REFERENCES core.Company (Id),
    TransactionTypeId         int            NOT NULL CONSTRAINT FK_SI_Tt REFERENCES core.TransactionType (Id),
    InvoiceKind               tinyint        NOT NULL,
    NumberSeriesId            int            NULL     CONSTRAINT FK_SI_Series REFERENCES core.NumberSeries (Id),
    Number                    nvarchar(30)   NULL,
    DocDate                   date           NOT NULL,
    TaxPointDate              date           NULL,
    PartnerId                 int            NOT NULL CONSTRAINT FK_SI_Partner REFERENCES core.Partner (Id),
    PayerPartnerId            int            NULL     CONSTRAINT FK_SI_Payer REFERENCES core.Partner (Id),
    BillingAddressId          int            NULL     CONSTRAINT FK_SI_BillAddr REFERENCES core.PartnerAddress (Id),
    DeliveryPointId           int            NULL     CONSTRAINT FK_SI_DeliveryPoint REFERENCES sales.CustomerDeliveryPoint (Id),
    WarehouseId               int            NULL,
    CurrencyCode              char(3)        NOT NULL CONSTRAINT FK_SI_Currency REFERENCES core.Currency (Code),
    ExchangeRate              decimal(19,6)  NOT NULL CONSTRAINT DF_SI_Rate DEFAULT (1),
    ExchangeRateDate          date           NULL,
    VatOnCollection           bit            NOT NULL CONSTRAINT DF_SI_VatColl DEFAULT (0),
    PaymentMethodId           int            NULL     CONSTRAINT FK_SI_PayMethod REFERENCES core.PaymentMethod (Id),
    PaymentTermDays           smallint       NOT NULL CONSTRAINT DF_SI_Term DEFAULT (0),
    PaymentScheduleTemplateId int            NULL,
    DueDate                   date           NOT NULL,
    CustomerOrderRef          nvarchar(50)   NULL,
    ContractRef               nvarchar(50)   NULL,
    BuyerReference            nvarchar(100)  NULL,
    SalesAgentId              int            NULL     CONSTRAINT FK_SI_Agent REFERENCES sales.SalesAgent (Id),
    CostCenterId              int            NULL,
    ProjectId                 int            NULL,
    BillingPlanId             bigint         NULL,
    NetAmount                 decimal(19,4)  NOT NULL CONSTRAINT DF_SI_Net DEFAULT (0),
    VatAmount                 decimal(19,4)  NOT NULL CONSTRAINT DF_SI_Vat DEFAULT (0),
    TotalAmount               decimal(19,4)  NOT NULL CONSTRAINT DF_SI_Total DEFAULT (0),
    AdvanceSettledAmount      decimal(19,4)  NOT NULL CONSTRAINT DF_SI_Adv DEFAULT (0),
    AmountDue                 decimal(19,4)  NOT NULL CONSTRAINT DF_SI_Due DEFAULT (0),
    NetAmountRon              decimal(19,4)  NOT NULL CONSTRAINT DF_SI_NetRon DEFAULT (0),
    VatAmountRon              decimal(19,4)  NOT NULL CONSTRAINT DF_SI_VatRon DEFAULT (0),
    TotalAmountRon            decimal(19,4)  NOT NULL CONSTRAINT DF_SI_TotalRon DEFAULT (0),
    CostAmountRon             decimal(19,4)  NOT NULL CONSTRAINT DF_SI_Cost DEFAULT (0),
    EInvoiceStatus            tinyint        NOT NULL CONSTRAINT DF_SI_Ef DEFAULT (0),
    EInvoiceUploadIndex       bigint         NULL,
    EInvoiceDownloadId        bigint         NULL,
    EInvoiceSentAt            datetime2(0)   NULL,
    EInvoiceDeadline          date           NULL,
    PrintTemplateId           int            NULL,
    EmailedAt                 datetime2(0)   NULL,
    EmailTo                   nvarchar(254)  NULL,
    [Status]                  tinyint        NOT NULL CONSTRAINT DF_SI_Status DEFAULT (1),
    Notes                     nvarchar(1000) NULL,
    LegalMentions             nvarchar(1000) NULL,
    CreatedAt                 datetime2(3)   NOT NULL CONSTRAINT DF_SI_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy                 int            NOT NULL,
    ModifiedAt                datetime2(3)   NULL,
    ModifiedBy                int            NULL,
    ValidatedAt               datetime2(3)   NULL,
    ValidatedBy               int            NULL,
    RowVersion                rowversion     NOT NULL,
    NumberKey                 AS UPPER(Number) PERSISTED,                                       -- SQL-24: cautarea dupa numar fara majuscule exacte
    CONSTRAINT CK_SI_Kind CHECK (InvoiceKind BETWEEN 1 AND 5),
    CONSTRAINT CK_SI_Status CHECK ([Status] IN (1, 3, 4, 8, 9)),
    CONSTRAINT CK_SI_Ef CHECK (EInvoiceStatus BETWEEN 0 AND 6),
    CONSTRAINT CK_SI_Number CHECK ([Status] IN (1, 9) OR (Number IS NOT NULL AND NumberSeriesId IS NOT NULL)),
    CONSTRAINT CK_SI_DueDate CHECK (DueDate >= DocDate),
    CONSTRAINT CK_SI_AmountDue CHECK (AmountDue = TotalAmount - AdvanceSettledAmount),
    CONSTRAINT CK_SI_Fx CHECK (CurrencyCode = 'RON' OR ExchangeRateDate IS NOT NULL OR [Status] = 1)
);
CREATE UNIQUE INDEX UX_SI_Number ON sales.SalesInvoice (CompanyId, NumberSeriesId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_SI_Partner ON sales.SalesInvoice (CompanyId, PartnerId, DocDate);
CREATE INDEX IX_SI_Status ON sales.SalesInvoice (CompanyId, [Status], DocDate);
CREATE INDEX IX_SI_NumberKey ON sales.SalesInvoice (CompanyId, NumberKey);
CREATE INDEX IX_SI_Series ON sales.SalesInvoice (NumberSeriesId, DocDate) WHERE NumberSeriesId IS NOT NULL;
CREATE INDEX IX_SI_EInvoice ON sales.SalesInvoice (CompanyId, EInvoiceStatus) WHERE EInvoiceStatus IN (1, 2, 4, 5, 6);
GO

-- Linia: SourceKind 1 aviz (si avizul intern al facturii cu livrare) · 2 comanda · 3 plan · 4 raport de consum · 5 manuala · 6 regularizarea avansului.
-- Valorile copiate din sursa (V5 regula 3), cu categoria de TVA, motivul de scutire (BT-121) si codurile e-Factura. Costul vine din aviz (sau din avizul intern
-- dupa validare). Linia de regularizare (6) are cantitate si valori negative.
CREATE TABLE sales.SalesInvoiceLine (
    Id                      bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesInvoiceLine PRIMARY KEY,
    InvoiceId               bigint         NOT NULL CONSTRAINT FK_SIL_Invoice REFERENCES sales.SalesInvoice (Id),
    [LineNo]                smallint       NOT NULL,
    SourceKind              tinyint        NOT NULL,
    DeliveryNoteLineId      bigint         NULL     CONSTRAINT FK_SIL_DnLine REFERENCES sales.SalesDeliveryNoteLine (Id),
    SalesOrderLineId        bigint         NULL     CONSTRAINT FK_SIL_OrderLine REFERENCES sales.SalesOrderLine (Id),
    BillingPlanLineId       bigint         NULL,
    ConsignmentReportLineId bigint         NULL,
    AdvanceInvoiceId        bigint         NULL     CONSTRAINT FK_SIL_Advance REFERENCES sales.SalesInvoice (Id),
    ItemVariantId           int            NULL     CONSTRAINT FK_SIL_Variant REFERENCES core.ItemVariant (Id),
    ServiceText             nvarchar(300)  NULL,
    UomId                   int            NOT NULL CONSTRAINT FK_SIL_Uom REFERENCES core.UnitOfMeasure (Id),
    Qty                     decimal(19,6)  NOT NULL,
    QtyBase                 decimal(19,6)  NOT NULL,
    ListPrice               decimal(19,6)  NULL,
    UnitPrice               decimal(19,6)  NOT NULL,
    DiscountPct             decimal(9,4)   NOT NULL CONSTRAINT DF_SIL_Discount DEFAULT (0),
    VatRateId               int            NOT NULL CONSTRAINT FK_SIL_Vat REFERENCES core.VatRate (Id),
    VatPercent              decimal(9,4)   NOT NULL,
    VatCategoryCode         varchar(2)     NOT NULL,
    VatExemptionReasonId    int            NULL     CONSTRAINT FK_SIL_Exemption REFERENCES core.VatExemptionReason (Id),
    NetAmount               decimal(19,4)  NOT NULL,
    VatAmount               decimal(19,4)  NOT NULL,
    NetAmountRon            decimal(19,4)  NOT NULL,
    VatAmountRon            decimal(19,4)  NOT NULL,
    CustomerItemCode        nvarchar(50)   NULL,
    CnCode                  nvarchar(10)   NULL,
    CpvCode                 nvarchar(12)   NULL,
    DeliveryPointId         int            NULL,
    DeliveryDate            date           NULL,
    UnitCostRon             decimal(19,6)  NULL,
    CostAmountRon           decimal(19,4)  NULL,
    CostCenterId            int            NULL,
    ProjectId               int            NULL,
    CONSTRAINT UQ_SIL UNIQUE (InvoiceId, [LineNo]),
    CONSTRAINT CK_SIL_Kind CHECK (SourceKind BETWEEN 1 AND 6),
    CONSTRAINT CK_SIL_Source CHECK ((SourceKind = 1 AND DeliveryNoteLineId IS NOT NULL) OR (SourceKind = 2 AND SalesOrderLineId IS NOT NULL)
        OR (SourceKind = 3 AND BillingPlanLineId IS NOT NULL) OR (SourceKind = 4 AND ConsignmentReportLineId IS NOT NULL) OR SourceKind = 5
        OR (SourceKind = 6 AND AdvanceInvoiceId IS NOT NULL)),
    CONSTRAINT CK_SIL_Item CHECK (ItemVariantId IS NOT NULL OR ServiceText IS NOT NULL),
    CONSTRAINT CK_SIL_Qty CHECK ((SourceKind = 6 OR (Qty > 0 AND QtyBase > 0)) AND UnitPrice >= 0),
    CONSTRAINT CK_SIL_Category CHECK (VatCategoryCode IN ('S', 'Z', 'E', 'AE', 'K', 'G', 'O'))
);
CREATE INDEX IX_SIL_DnLine ON sales.SalesInvoiceLine (DeliveryNoteLineId) INCLUDE (InvoiceId, QtyBase) WHERE DeliveryNoteLineId IS NOT NULL;
CREATE INDEX IX_SIL_OrderLine ON sales.SalesInvoiceLine (SalesOrderLineId) INCLUDE (InvoiceId, QtyBase) WHERE SalesOrderLineId IS NOT NULL;
CREATE INDEX IX_SIL_Advance ON sales.SalesInvoiceLine (AdvanceInvoiceId) WHERE AdvanceInvoiceId IS NOT NULL;
GO

-- Rezumatul TVA (V5 3.1, regula 4): o linie pe categorie si cota; baza = suma liniilor, TVA = baza × cota rotunjit la 2 zecimale (EN 16931, BR-CO-17).
-- Sursa totalurilor facturii, a e-Facturii si a notei contabile.
CREATE TABLE sales.SalesInvoiceVatSummary (
    InvoiceId           bigint         NOT NULL CONSTRAINT FK_SIVS_Invoice REFERENCES sales.SalesInvoice (Id),
    VatCategoryCode     varchar(2)     NOT NULL,
    VatRate             decimal(9,4)   NOT NULL,
    TaxableAmount       decimal(19,4)  NOT NULL,
    VatAmount           decimal(19,4)  NOT NULL,
    TaxableAmountRon    decimal(19,4)  NOT NULL,
    VatAmountRon        decimal(19,4)  NOT NULL,
    ExemptionReasonCode varchar(30)    NULL,
    ExemptionReasonText nvarchar(300)  NULL,
    CONSTRAINT PK_SalesInvoiceVatSummary PRIMARY KEY (InvoiceId, VatCategoryCode, VatRate)
);
GO

-- Scadentele (V5 3.1): suma lor e egala cu AmountDue (52511).
CREATE TABLE sales.SalesInvoiceDueDate (
    InvoiceId bigint         NOT NULL CONSTRAINT FK_SIDD_Invoice REFERENCES sales.SalesInvoice (Id),
    Seq       tinyint        NOT NULL,
    DueDate   date           NOT NULL,
    Amount    decimal(19,4)  NOT NULL,
    CONSTRAINT PK_SalesInvoiceDueDate PRIMARY KEY (InvoiceId, Seq),
    CONSTRAINT CK_SIDD_Amount CHECK (Amount > 0)
);
CREATE INDEX IX_SIDD_DueDate ON sales.SalesInvoiceDueDate (DueDate);
GO

-- Sabloanele de scadente in transe (V5 3.8): sablonul livrat (CompanyId gol, seed 10_PaymentScheduleTemplates.sql) sau al firmei; procentele insumeaza 100.
CREATE TABLE sales.PaymentScheduleTemplate (
    Id         int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PaymentScheduleTemplate PRIMARY KEY,
    CompanyId  int               NULL CONSTRAINT FK_PST_Company REFERENCES core.Company (Id),
    Code       nvarchar(20)      NOT NULL,
    Name       nvarchar(100)     NOT NULL,
    IsActive   bit               NOT NULL CONSTRAINT DF_PST_IsActive DEFAULT (1),
    CreatedAt  datetime2(3)      NOT NULL CONSTRAINT DF_PST_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy  int               NOT NULL,
    ModifiedAt datetime2(3)      NULL,
    ModifiedBy int               NULL,
    RowVersion rowversion        NOT NULL,
    CodeKey    AS UPPER(Code) PERSISTED
);
CREATE UNIQUE INDEX UX_PST_Code ON sales.PaymentScheduleTemplate (CompanyId, CodeKey);
GO

CREATE TABLE sales.PaymentScheduleTemplateLine (
    TemplateId int           NOT NULL CONSTRAINT FK_PSTL_Template REFERENCES sales.PaymentScheduleTemplate (Id),
    Seq        tinyint       NOT NULL,
    Pct        decimal(9,4)  NOT NULL,
    DaysAfter  smallint      NOT NULL,
    CONSTRAINT PK_PaymentScheduleTemplateLine PRIMARY KEY (TemplateId, Seq),
    CONSTRAINT CK_PSTL CHECK (Pct > 0 AND Pct <= 100 AND DaysAfter BETWEEN 0 AND 730)
);
GO

-- Conditiile clientului (V1 3.4, completare V5): sablonul de scadente si regimul de autoritate publica (Legea 72/2013: termen peste PublicAuthorityMaxTermDays
-- blocat, 52512, cu exceptia contractului care prevede alt termen).
ALTER TABLE sales.CustomerTerms ADD
    PaymentScheduleTemplateId  int NULL CONSTRAINT FK_CustomerTerms_Schedule REFERENCES sales.PaymentScheduleTemplate (Id),
    IsPublicAuthority          bit NOT NULL CONSTRAINT DF_CustomerTerms_IsPublicAuthority DEFAULT (0),
    AuthorityLongerTermAllowed bit NOT NULL CONSTRAINT DF_CustomerTerms_AuthorityLongerTerm DEFAULT (0);
GO

ALTER TABLE sales.SalesInvoice ADD CONSTRAINT FK_SI_Schedule FOREIGN KEY (PaymentScheduleTemplateId) REFERENCES sales.PaymentScheduleTemplate (Id);
GO

-- Setarile V5 (V5 3.10, completare la V1 3.9). MassInvoicingMode: 0 doar manual · 1 zilnic la MassInvoicingTime. EInvoiceSendMode: 1 imediat · 2 la orele
-- din EInvoiceSendTimes. UninvoicedVatAtMonthEnd: 1 decontul lunii livrarii · 2 decontul lunii facturii (de confirmat cu consultantul fiscal).
ALTER TABLE sales.SalesSettings ADD
    MassInvoicingMode          tinyint       NOT NULL CONSTRAINT DF_SalesSettings_MassMode DEFAULT (0),
    MassInvoicingTime          time(0)       NOT NULL CONSTRAINT DF_SalesSettings_MassTime DEFAULT ('20:00'),
    MassInvoicingAutoValidate  bit           NOT NULL CONSTRAINT DF_SalesSettings_MassAuto DEFAULT (1),
    EmailOnValidation          bit           NOT NULL CONSTRAINT DF_SalesSettings_EmailOnValidation DEFAULT (1),
    EInvoiceSendMode           tinyint       NOT NULL CONSTRAINT DF_SalesSettings_EInvoiceSendMode DEFAULT (1),
    EInvoiceSendTimes          nvarchar(50)  NULL,
    EInvoiceForeignPartners    bit           NOT NULL CONSTRAINT DF_SalesSettings_EInvoiceForeign DEFAULT (0),
    EInvoiceAttachPdf          bit           NOT NULL CONSTRAINT DF_SalesSettings_EInvoiceAttachPdf DEFAULT (0),
    AdvanceInvoiceSeriesId     int           NULL     CONSTRAINT FK_SalesSettings_AdvanceSeries REFERENCES core.NumberSeries (Id),
    UninvoicedVatAtMonthEnd    tinyint       NOT NULL CONSTRAINT DF_SalesSettings_UninvoicedVat DEFAULT (1),
    PublicAuthorityMaxTermDays smallint      NOT NULL CONSTRAINT DF_SalesSettings_AuthorityTerm DEFAULT (30),
    CashPaymentLimitCheck      bit           NOT NULL CONSTRAINT DF_SalesSettings_CashCheck DEFAULT (1),
    CashPaymentLimitAmount     decimal(19,2) NOT NULL CONSTRAINT DF_SalesSettings_CashLimit DEFAULT (5000),
    CONSTRAINT CK_SalesSettings_V5 CHECK (MassInvoicingMode IN (0, 1) AND EInvoiceSendMode IN (1, 2) AND UninvoicedVatAtMonthEnd IN (1, 2)
        AND PublicAuthorityMaxTermDays >= 0 AND CashPaymentLimitAmount >= 0);
GO

-- Avizul intern al facturii cu livrare (V4 3.6): legat de factura lui.
ALTER TABLE sales.SalesDeliveryNote ADD InvoiceId bigint NULL CONSTRAINT FK_SDN_Invoice REFERENCES sales.SalesInvoice (Id);
GO
CREATE INDEX IX_SDN_Invoice ON sales.SalesDeliveryNote (InvoiceId) WHERE InvoiceId IS NOT NULL;
GO
