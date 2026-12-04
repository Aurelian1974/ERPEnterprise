-- Vanzari V3.3 (02.03, V3 3.8, 3.10–3.12; V2 3.9): aprobarea pe valoare a ofertelor si comenzilor (regulile pe nivel si rol, jurnalul doar prin adaugare),
-- proforma (totala sau de avans, din comanda sau oferta) cu incasarile legate, importul comenzilor (fisierul, mesajele, liniile potrivite cu catalogul
-- clientului) si setarile noi. Regulile implicite se creeaza in seed (08_ApprovalRules.sql), dupa rolurile Vanzarilor.

ALTER TABLE sales.SalesSettings ADD
    OrderValueApproval        bit          NOT NULL CONSTRAINT DF_SalesSettings_OrderValueApproval DEFAULT (1),
    ReapprovalTolerancePct    decimal(9,4) NOT NULL CONSTRAINT DF_SalesSettings_ReapprovalTol DEFAULT (0),
    ImportAutoConfirm         bit          NOT NULL CONSTRAINT DF_SalesSettings_ImportAutoConfirm DEFAULT (1),
    ImportPriceTolerancePct   decimal(9,4) NOT NULL CONSTRAINT DF_SalesSettings_ImportPriceTol DEFAULT (0.5),
    OrderConfirmationSendMode tinyint      NOT NULL CONSTRAINT DF_SalesSettings_ConfirmationSend DEFAULT (1),
    AutoProformaOnAdvance     bit          NOT NULL CONSTRAINT DF_SalesSettings_AutoProforma DEFAULT (1),
    NewCustomerAdvancePct     decimal(9,4) NOT NULL CONSTRAINT DF_SalesSettings_NewCustomerAdvance DEFAULT (0),
    ProformaDueDays           smallint     NOT NULL CONSTRAINT DF_SalesSettings_ProformaDue DEFAULT (5),
    ApprovalRulesSeeded       bit          NOT NULL CONSTRAINT DF_SalesSettings_ApprovalSeeded DEFAULT (0),
    CONSTRAINT CK_SalesSettings_V33 CHECK (ReapprovalTolerancePct BETWEEN 0 AND 100 AND ImportPriceTolerancePct BETWEEN 0 AND 100
        AND OrderConfirmationSendMode IN (1, 2) AND NewCustomerAdvancePct BETWEEN 0 AND 100 AND ProformaDueDays BETWEEN 0 AND 365);
GO

-- Regulile de aprobare (V2 3.9): Kind 1 pret si discount (V2.2) · 2 valoare (V3 3.8) · 3 note de credit (V6). AppliesTo 1 oferte · 2 comenzi · 3 ambele.
-- Nivelul 0 este limita proprie a celui care face documentul; 1–3 sunt nivelurile de aprobare. NULL pe o limita = fara limita.
CREATE TABLE sales.SalesApprovalRule (
    Id                   int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesApprovalRule PRIMARY KEY,
    CompanyId            int           NOT NULL CONSTRAINT FK_SalesApprovalRule_Company REFERENCES core.Company (Id),
    Kind                 tinyint       NOT NULL,
    AppliesTo            tinyint       NOT NULL CONSTRAINT DF_SalesApprovalRule_AppliesTo DEFAULT (3),
    [Level]              tinyint       NOT NULL,
    RoleId               int           NOT NULL CONSTRAINT FK_SalesApprovalRule_Role REFERENCES core.Role (Id),
    MaxNetAmountRon      decimal(19,4) NULL,
    MaxExtraPaymentDays  smallint      NULL,
    MaxManualDiscountPct decimal(9,4)  NULL,
    MaxTotalDiscountPct  decimal(9,4)  NULL,
    MinMarginPct         decimal(9,4)  NULL,
    AllowBelowCost       bit           NULL,
    IsActive             bit           NOT NULL CONSTRAINT DF_SalesApprovalRule_Active DEFAULT (1),
    CreatedAt            datetime2(3)  NOT NULL CONSTRAINT DF_SalesApprovalRule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy            int           NOT NULL,
    ModifiedAt           datetime2(3)  NULL,
    ModifiedBy           int           NULL,
    RowVersion           rowversion    NOT NULL,
    CONSTRAINT UQ_SalesApprovalRule UNIQUE (CompanyId, Kind, [Level], RoleId),
    CONSTRAINT CK_SalesApprovalRule CHECK (Kind IN (1, 2, 3) AND AppliesTo IN (1, 2, 3) AND [Level] BETWEEN 0 AND 3
        AND (MaxNetAmountRon IS NULL OR MaxNetAmountRon >= 0) AND (MaxExtraPaymentDays IS NULL OR MaxExtraPaymentDays >= 0))
);
GO

-- Jurnalul aprobarilor (V3 3.8): Action 1 cerere · 2 aprobare · 3 respingere. DocumentType 1 oferta · 2 comanda.
CREATE TABLE sales.SalesApproval (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesApproval PRIMARY KEY,
    CompanyId     int           NOT NULL CONSTRAINT FK_SalesApproval_Company REFERENCES core.Company (Id),
    DocumentType  tinyint       NOT NULL,
    DocumentId    bigint        NOT NULL,
    Revision      smallint      NOT NULL,
    RequiredLevel tinyint       NOT NULL,
    [Action]      tinyint       NOT NULL,
    NetAmountRon  decimal(19,4) NOT NULL,
    ExtraDays     smallint      NOT NULL CONSTRAINT DF_SalesApproval_ExtraDays DEFAULT (0),
    Comment       nvarchar(500) NULL,
    ActorId       int           NOT NULL,
    At            datetime2(3)  NOT NULL CONSTRAINT DF_SalesApproval_At DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_SalesApproval CHECK (DocumentType IN (1, 2) AND [Action] IN (1, 2, 3))
);
CREATE INDEX IX_SalesApproval_Document ON sales.SalesApproval (DocumentType, DocumentId, At DESC);
GO
CREATE TRIGGER sales.TR_SalesApproval_AppendOnly ON sales.SalesApproval
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    THROW 52019, N'Jurnalul aprobărilor se completează doar prin adăugare.', 1;
END;
GO

ALTER TABLE sales.SalesQuote ADD RequiredApprovalLevel tinyint NULL;
GO

-- Comanda: nivelul cerut, aprobarea, semnul ApprovalHold (comanda confirmata revizuita peste valoarea aprobata asteapta aprobarea; nu intra in
-- dispozitii), eliberarea avansului fara incasare si mesajul de import din care vine.
ALTER TABLE sales.SalesOrder ADD
    RequiredApprovalLevel tinyint       NULL,
    ApprovalHold          bit           NOT NULL CONSTRAINT DF_SalesOrder_ApprovalHold DEFAULT (0),
    ApprovedAt            datetime2(3)  NULL,
    ApprovedBy            int           NULL,
    AdvanceReleasedAt     datetime2(3)  NULL,
    AdvanceReleasedBy     int           NULL,
    AdvanceReleaseReason  nvarchar(500) NULL,
    ImportMessageId       bigint        NULL;
GO

-- Proforma (V3 3.11): Kind 1 integrala · 2 de avans (procent sau suma). Status 1 Ciorna · 3 Emisa · 4 Incasata · 9 Anulata. Numarul (seria PF) se aloca la emitere.
CREATE TABLE sales.SalesProforma (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesProforma PRIMARY KEY,
    CompanyId         int            NOT NULL CONSTRAINT FK_SalesProforma_Company REFERENCES core.Company (Id),
    TransactionTypeId int            NOT NULL CONSTRAINT FK_SalesProforma_Tt REFERENCES core.TransactionType (Id),
    Number            nvarchar(30)   NULL,
    DocDate           date           NOT NULL,
    DueDate           date           NOT NULL,
    Kind              tinyint        NOT NULL,
    PartnerId         int            NOT NULL CONSTRAINT FK_SalesProforma_Partner REFERENCES core.Partner (Id),
    SalesOrderId      bigint         NULL     CONSTRAINT FK_SalesProforma_Order REFERENCES sales.SalesOrder (Id),
    SalesQuoteId      bigint         NULL     CONSTRAINT FK_SalesProforma_Quote REFERENCES sales.SalesQuote (Id),
    AdvancePct        decimal(9,4)   NULL,
    AdvanceAmount     decimal(19,4)  NULL,
    CurrencyCode      char(3)        NOT NULL CONSTRAINT FK_SalesProforma_Currency REFERENCES core.Currency (Code),
    ExchangeRate      decimal(19,6)  NOT NULL CONSTRAINT DF_SalesProforma_Rate DEFAULT (1),
    NetAmount         decimal(19,4)  NOT NULL CONSTRAINT DF_SalesProforma_Net DEFAULT (0),
    VatAmount         decimal(19,4)  NOT NULL CONSTRAINT DF_SalesProforma_Vat DEFAULT (0),
    TotalAmount       decimal(19,4)  NOT NULL CONSTRAINT DF_SalesProforma_Total DEFAULT (0),
    TotalAmountRon    decimal(19,4)  NOT NULL CONSTRAINT DF_SalesProforma_TotalRon DEFAULT (0),
    PaidAmount        decimal(19,4)  NOT NULL CONSTRAINT DF_SalesProforma_Paid DEFAULT (0),
    [Status]          tinyint        NOT NULL CONSTRAINT DF_SalesProforma_Status DEFAULT (1),
    Email             nvarchar(254)  NULL,
    Note              nvarchar(1000) NULL,
    IssuedAt          datetime2(3)   NULL,
    IssuedBy          int            NULL,
    PaidAt            datetime2(3)   NULL,
    CancelledAt       datetime2(3)   NULL,
    CancelledBy       int            NULL,
    CancelNote        nvarchar(500)  NULL,
    CreatedAt         datetime2(3)   NOT NULL CONSTRAINT DF_SalesProforma_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int            NOT NULL,
    ModifiedAt        datetime2(3)   NULL,
    ModifiedBy        int            NULL,
    RowVersion        rowversion     NOT NULL,
    CONSTRAINT CK_SalesProforma CHECK (Kind IN (1, 2) AND [Status] IN (1, 3, 4, 9) AND DueDate >= DocDate
        AND (Kind = 1 OR (AdvancePct > 0 AND AdvancePct <= 100) OR AdvanceAmount > 0))
);
CREATE UNIQUE INDEX UX_SalesProforma_Number ON sales.SalesProforma (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_SalesProforma_Order ON sales.SalesProforma (SalesOrderId) INCLUDE (Kind, [Status], TotalAmount, PaidAmount) WHERE SalesOrderId IS NOT NULL;
CREATE INDEX IX_SalesProforma_Partner ON sales.SalesProforma (CompanyId, PartnerId, [Status]);
GO

-- Liniile: din liniile sursei (totala) sau cate una pe cota de TVA (avans, „Avans X% la comanda CV …”).
CREATE TABLE sales.SalesProformaLine (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesProformaLine PRIMARY KEY,
    ProformaId    bigint         NOT NULL CONSTRAINT FK_SalesProformaLine_Proforma REFERENCES sales.SalesProforma (Id),
    [LineNo]      smallint       NOT NULL,
    SourceLineId  bigint         NULL,
    ItemVariantId int            NULL     CONSTRAINT FK_SalesProformaLine_Variant REFERENCES core.ItemVariant (Id),
    UomId         int            NULL     CONSTRAINT FK_SalesProformaLine_Uom REFERENCES core.UnitOfMeasure (Id),
    Qty           decimal(19,6)  NULL,
    UnitPrice     decimal(19,6)  NULL,
    [Description] nvarchar(1000) NOT NULL,
    VatRateId     int            NULL     CONSTRAINT FK_SalesProformaLine_Vat REFERENCES core.VatRate (Id),
    VatPercent    decimal(9,4)   NOT NULL,
    NetAmount     decimal(19,4)  NOT NULL,
    VatAmount     decimal(19,4)  NOT NULL,
    CONSTRAINT UQ_SalesProformaLine UNIQUE (ProformaId, [LineNo])
);
GO

-- Incasarile legate (V3 3.11): MatchedBy 1 automat (IncasareInregistrata cu numarul proformei) · 2 manual; dezlegarea pastreaza randul (UnlinkedAt).
CREATE TABLE sales.SalesProformaPayment (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesProformaPayment PRIMARY KEY,
    ProformaId       bigint        NOT NULL CONSTRAINT FK_SalesProformaPayment_Proforma REFERENCES sales.SalesProforma (Id),
    SourceModule     nvarchar(30)  NOT NULL,
    SourceDocumentId bigint        NOT NULL,
    SourceLineId     bigint        NOT NULL,
    Number           nvarchar(30)  NULL,
    PaymentDate      date          NOT NULL,
    Amount           decimal(19,4) NOT NULL,
    AmountRon        decimal(19,4) NOT NULL,
    MatchedBy        tinyint       NOT NULL,
    LinkedAt         datetime2(3)  NOT NULL CONSTRAINT DF_SalesProformaPayment_LinkedAt DEFAULT (sysutcdatetime()),
    LinkedBy         int           NOT NULL,
    UnlinkedAt       datetime2(3)  NULL,
    UnlinkedBy       int           NULL,
    CONSTRAINT CK_SalesProformaPayment CHECK (Amount > 0 AND MatchedBy IN (1, 2))
);
CREATE UNIQUE INDEX UX_SalesProformaPayment_Source ON sales.SalesProformaPayment (ProformaId, SourceModule, SourceLineId) WHERE UnlinkedAt IS NULL;
GO

-- Profilurile CSV ale importului (V3 3.10): coloanele campurilor (ColumnsJson: { "CustomerOrderRef": 1, "Gtin": 4, ... }, numerotate de la 1),
-- separatorul, antetul, formatul datei. Un profil poate fi al unui client.
CREATE TABLE sales.OrderImportProfile (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_OrderImportProfile PRIMARY KEY,
    CompanyId        int           NOT NULL CONSTRAINT FK_OrderImportProfile_Company REFERENCES core.Company (Id),
    Code             nvarchar(20)  NOT NULL,
    Name             nvarchar(100) NOT NULL,
    PartnerId        int           NULL     CONSTRAINT FK_OrderImportProfile_Partner REFERENCES core.Partner (Id),
    Delimiter        nchar(1)      NOT NULL CONSTRAINT DF_OrderImportProfile_Delimiter DEFAULT (N';'),
    HasHeader        bit           NOT NULL CONSTRAINT DF_OrderImportProfile_Header DEFAULT (1),
    DecimalSeparator nchar(1)      NOT NULL CONSTRAINT DF_OrderImportProfile_Decimal DEFAULT (N','),
    DateFormat       nvarchar(20)  NOT NULL CONSTRAINT DF_OrderImportProfile_Date DEFAULT (N'dd.MM.yyyy'),
    ColumnsJson      nvarchar(max) NOT NULL,
    IsActive         bit           NOT NULL CONSTRAINT DF_OrderImportProfile_Active DEFAULT (1),
    CreatedAt        datetime2(3)  NOT NULL CONSTRAINT DF_OrderImportProfile_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy        int           NOT NULL,
    ModifiedAt       datetime2(3)  NULL,
    ModifiedBy       int           NULL,
    RowVersion       rowversion    NOT NULL,
    CONSTRAINT UQ_OrderImportProfile UNIQUE (CompanyId, Code),
    CONSTRAINT CK_OrderImportProfile_Json CHECK (ISJSON(ColumnsJson) = 1)
);
GO

-- Importul (V3 3.10, 4.5): Format 1 Excel (sablonul livrat) · 2 CSV (profil) · 3 EDIFACT ORDERS D96A · 4 XML UBL Order. Un fisier are unul sau mai multe mesaje.
CREATE TABLE sales.SalesOrderImport (
    Id           bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesOrderImport PRIMARY KEY,
    CompanyId    int           NOT NULL CONSTRAINT FK_SalesOrderImport_Company REFERENCES core.Company (Id),
    Format       tinyint       NOT NULL,
    ProfileId    int           NULL     CONSTRAINT FK_SalesOrderImport_Profile REFERENCES sales.OrderImportProfile (Id),
    FileName     nvarchar(260) NOT NULL,
    AttachmentId int           NULL     CONSTRAINT FK_SalesOrderImport_Attachment REFERENCES core.Attachment (Id),
    ImportedAt   datetime2(3)  NOT NULL CONSTRAINT DF_SalesOrderImport_At DEFAULT (sysutcdatetime()),
    ImportedBy   int           NOT NULL,
    CONSTRAINT CK_SalesOrderImport_Format CHECK (Format BETWEEN 1 AND 4)
);
CREATE INDEX IX_SalesOrderImport_Company ON sales.SalesOrderImport (CompanyId, ImportedAt DESC);
GO

-- Mesajele: Status 1 Comanda creata (ciorna) · 2 Confirmata automat · 3 Duplicat · 4 Eroare (clientul negasit, fara linii).
CREATE TABLE sales.SalesOrderImportMessage (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesOrderImportMessage PRIMARY KEY,
    ImportId          bigint         NOT NULL CONSTRAINT FK_SalesOrderImportMessage_Import REFERENCES sales.SalesOrderImport (Id),
    MessageNo         smallint       NOT NULL,
    CustomerOrderRef  nvarchar(50)   NULL,
    CustomerOrderDate date           NULL,
    BuyerFiscalCode   nvarchar(30)   NULL,
    BuyerGln          nvarchar(20)   NULL,
    DeliveryGln       nvarchar(20)   NULL,
    PartnerId         int            NULL     CONSTRAINT FK_SalesOrderImportMessage_Partner REFERENCES core.Partner (Id),
    DeliveryPointId   int            NULL     CONSTRAINT FK_SalesOrderImportMessage_DeliveryPoint REFERENCES sales.CustomerDeliveryPoint (Id),
    RequestedDate     date           NULL,
    SalesOrderId      bigint         NULL,     -- fara cheie straina: ciorna stearsa lasa mesajul (comanda refacuta la rezolvare)
    [Status]          tinyint        NOT NULL,
    ErrorText         nvarchar(1000) NULL,
    CONSTRAINT UQ_SalesOrderImportMessage UNIQUE (ImportId, MessageNo),
    CONSTRAINT CK_SalesOrderImportMessage CHECK ([Status] BETWEEN 1 AND 4)
);
CREATE INDEX IX_SalesOrderImportMessage_Order ON sales.SalesOrderImportMessage (SalesOrderId) WHERE SalesOrderId IS NOT NULL;
GO

-- Liniile: MatchStatus 1 Sigura · 2 Probabila · 3 Fara potrivire · 4 Nelistata · 5 Ignorata. Liniile 2–4 se rezolva inainte de confirmare (52212).
CREATE TABLE sales.SalesOrderImportLine (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesOrderImportLine PRIMARY KEY,
    MessageId        bigint         NOT NULL CONSTRAINT FK_SalesOrderImportLine_Message REFERENCES sales.SalesOrderImportMessage (Id),
    [LineNo]         smallint       NOT NULL,
    OurCode          nvarchar(50)   NULL,
    Gtin             nvarchar(20)   NULL,
    CustomerCode     nvarchar(50)   NULL,
    [Name]           nvarchar(300)  NULL,
    UomCode          nvarchar(10)   NULL,
    Qty              decimal(19,6)  NOT NULL,
    UnitPrice        decimal(19,6)  NULL,
    RequestedDate    date           NULL,
    ItemVariantId    int            NULL     CONSTRAINT FK_SalesOrderImportLine_Variant REFERENCES core.ItemVariant (Id),
    UomId            int            NULL     CONSTRAINT FK_SalesOrderImportLine_Uom REFERENCES core.UnitOfMeasure (Id),
    MatchStatus      tinyint        NOT NULL,
    MatchStep        tinyint        NULL,
    PriceDiffPct     decimal(9,4)   NULL,
    OrderLineId      bigint         NULL,
    ResolvedAt       datetime2(3)   NULL,
    ResolvedBy       int            NULL,
    CONSTRAINT UQ_SalesOrderImportLine UNIQUE (MessageId, [LineNo]),
    CONSTRAINT CK_SalesOrderImportLine CHECK (MatchStatus BETWEEN 1 AND 5 AND Qty > 0)
);
GO

ALTER TABLE sales.SalesOrder ADD CONSTRAINT FK_SalesOrder_ImportMessage FOREIGN KEY (ImportMessageId) REFERENCES sales.SalesOrderImportMessage (Id);
GO
