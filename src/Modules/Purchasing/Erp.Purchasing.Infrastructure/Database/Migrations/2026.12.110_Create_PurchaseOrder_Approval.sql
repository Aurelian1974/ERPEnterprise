-- Achizitii A3.1 (02.04, A3 3 si 7; A2 3.2): comanda la furnizor (antet, linii, livrari esalonate), regulile de aprobare si jurnalul aprobarilor
-- (comune referatelor si comenzilor, deosebite prin DocumentType; regulile se aduc in A3.1, planul A0–A7, decizia 1) si setarile A3 ale firmei si
-- ale furnizorului. Gestiunea de livrare si gestiunea implicita nu au cheie straina (schema inv se creeaza dupa purch); o verifica procedura de
-- salvare (53212). Reviziile si confirmarile (PurchaseOrderRevision, PurchaseOrderConfirmation) vin la A3.2.

-- Setarile A3 (A3 3.4). OrderPdfTemplateId exista deja de la A1.1.
ALTER TABLE purch.PurchaseSettings ADD
    OrderConfirmationRequired     bit          NOT NULL CONSTRAINT DF_PurchaseSettings_OrderConfirmationRequired DEFAULT (0),
    OrderConfirmationReminderDays tinyint      NOT NULL CONSTRAINT DF_PurchaseSettings_OrderConfirmationReminderDays DEFAULT (2),
    OverdueReminderDays           tinyint      NOT NULL CONSTRAINT DF_PurchaseSettings_OverdueReminderDays DEFAULT (1),
    OrderReapprovalTolerancePct   decimal(9,4) NOT NULL CONSTRAINT DF_PurchaseSettings_OrderReapprovalTolerancePct DEFAULT (0),
    OrderSendMode                 tinyint      NOT NULL CONSTRAINT DF_PurchaseSettings_OrderSendMode DEFAULT (1),
    OrderApprovalRulesSeeded      bit          NOT NULL CONSTRAINT DF_PurchaseSettings_OrderApprovalRulesSeeded DEFAULT (0);
GO
ALTER TABLE purch.PurchaseSettings ADD
    CONSTRAINT CK_PurchaseSettings_OrderA3 CHECK (OrderReapprovalTolerancePct BETWEEN 0 AND 100 AND OrderSendMode IN (1, 2));
GO

-- Conditiile furnizorului A3: confirmarea ceruta (NULL = urmeaza setarea firmei) si reamintirile automate (A3 3.4).
ALTER TABLE purch.SupplierTerms ADD
    ConfirmationRequired bit NULL,
    AutoEmailSupplier    bit NOT NULL CONSTRAINT DF_SupplierTerms_AutoEmailSupplier DEFAULT (1);
GO

-- Regulile de aprobare (A2 3.2). CostCenterKey (0 = regula generala a nivelului) face unicitatea posibila pe coloana nulabila.
-- ApproverKind: 1 rol din firma, 2 utilizatori anume (PurchaseApprovalRuleUser), 3 responsabilul centrului de cost al documentului.
CREATE TABLE purch.PurchaseApprovalRule (
    Id             int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseApprovalRule PRIMARY KEY,
    CompanyId      int               NOT NULL CONSTRAINT FK_PurchaseApprovalRule_Company REFERENCES core.Company (Id),
    DocumentType   varchar(40)       NOT NULL,
    [Level]        tinyint           NOT NULL,
    ThresholdRon   decimal(19,4)     NOT NULL,
    Basis          tinyint           NOT NULL CONSTRAINT DF_PurchaseApprovalRule_Basis DEFAULT (1),
    CostCenterId   int               NULL CONSTRAINT FK_PurchaseApprovalRule_CostCenter REFERENCES core.DimensionValue (Id),
    CostCenterKey  AS ISNULL(CostCenterId, 0) PERSISTED,
    ApproverKind   tinyint           NOT NULL,
    ApproverRoleId int               NULL CONSTRAINT FK_PurchaseApprovalRule_Role REFERENCES core.Role (Id),
    MinApprovers   tinyint           NOT NULL CONSTRAINT DF_PurchaseApprovalRule_MinApprovers DEFAULT (1),
    IsActive       bit               NOT NULL CONSTRAINT DF_PurchaseApprovalRule_IsActive DEFAULT (1),
    CreatedAt      datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseApprovalRule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy      int               NOT NULL,
    ModifiedAt     datetime2(3)      NULL,
    ModifiedBy     int               NULL,
    RowVersion     rowversion        NOT NULL,
    CONSTRAINT CK_PurchaseApprovalRule_Level CHECK ([Level] BETWEEN 1 AND 3),
    CONSTRAINT CK_PurchaseApprovalRule_Threshold CHECK (ThresholdRon >= 0),
    CONSTRAINT CK_PurchaseApprovalRule_Basis CHECK (Basis IN (1, 2)),
    CONSTRAINT CK_PurchaseApprovalRule_Kind CHECK (ApproverKind IN (1, 2, 3) AND (ApproverKind <> 1 OR ApproverRoleId IS NOT NULL)),
    CONSTRAINT CK_PurchaseApprovalRule_Min CHECK (MinApprovers >= 1)
);
GO
CREATE UNIQUE INDEX UX_PurchaseApprovalRule_Level ON purch.PurchaseApprovalRule (CompanyId, DocumentType, [Level], CostCenterKey) WHERE IsActive = 1;
GO

CREATE TABLE purch.PurchaseApprovalRuleUser (
    RuleId int NOT NULL CONSTRAINT FK_PurchaseApprovalRuleUser_Rule REFERENCES purch.PurchaseApprovalRule (Id) ON DELETE CASCADE,
    UserId int NOT NULL CONSTRAINT FK_PurchaseApprovalRuleUser_User REFERENCES core.[User] (Id),
    CONSTRAINT PK_PurchaseApprovalRuleUser PRIMARY KEY (RuleId, UserId)
);
GO

-- Jurnalul aprobarilor, doar adaugare (SP-21). Decision: 1 Aprobat, 2 Returnat, 3 Respins.
CREATE TABLE purch.PurchaseApproval (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseApproval PRIMARY KEY,
    CompanyId        int               NOT NULL CONSTRAINT FK_PurchaseApproval_Company REFERENCES core.Company (Id),
    DocumentType     varchar(40)       NOT NULL,
    DocumentId       bigint            NOT NULL,
    [Level]          tinyint           NOT NULL,
    UserId           int               NOT NULL CONSTRAINT FK_PurchaseApproval_User REFERENCES core.[User] (Id),
    Decision         tinyint           NOT NULL,
    DecidedAt        datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseApproval_DecidedAt DEFAULT (sysutcdatetime()),
    Comment          nvarchar(1000)    NULL,
    ChangedLinesJson nvarchar(max)     NULL,
    CONSTRAINT CK_PurchaseApproval_Decision CHECK (Decision IN (1, 2, 3)),
    CONSTRAINT CK_PurchaseApproval_Json CHECK (ChangedLinesJson IS NULL OR ISJSON(ChangedLinesJson) = 1)
);
GO
CREATE INDEX IX_PurchaseApproval_Document ON purch.PurchaseApproval (DocumentType, DocumentId, [Level]);
GO
CREATE TRIGGER purch.TR_PurchaseApproval_AppendOnly ON purch.PurchaseApproval
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    THROW 50021, N'Jurnalul aprobărilor se completează doar prin adăugare.', 1;
END;
GO

-- Comanda la furnizor (A3 3.1). Status: 1 Ciorna, 2 De aprobat, 3 Confirmata, 4 Inchisa, 5 Aprobata, 6 Trimisa, 9 Anulata. Numarul se aloca la trimiterea
-- spre aprobare (seria CF). Valorile se calculeaza in handler (SP-13), NetAmountRon la cursul zilei comenzii.
CREATE TABLE purch.PurchaseOrder (
    Id                      bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseOrder PRIMARY KEY,
    CompanyId               int               NOT NULL CONSTRAINT FK_PurchaseOrder_Company REFERENCES core.Company (Id),
    Number                  nvarchar(30)      NULL,
    DocDate                 date              NOT NULL,
    TransactionTypeId       int               NOT NULL CONSTRAINT FK_PurchaseOrder_TransactionType REFERENCES core.TransactionType (Id),
    PartnerId               int               NOT NULL CONSTRAINT FK_PurchaseOrder_Partner REFERENCES core.Partner (Id),
    BuyerUserId             int               NOT NULL CONSTRAINT FK_PurchaseOrder_Buyer REFERENCES core.[User] (Id),
    CurrencyCode            char(3)           NOT NULL CONSTRAINT FK_PurchaseOrder_Currency REFERENCES core.Currency (Code),
    PaymentTermDays         smallint          NOT NULL CONSTRAINT DF_PurchaseOrder_PaymentTermDays DEFAULT (30),
    AdvancePct              decimal(9,4)      NOT NULL CONSTRAINT DF_PurchaseOrder_AdvancePct DEFAULT (0),
    Incoterm                char(3)           NULL,
    IncotermPlace           nvarchar(100)     NULL,
    TransportModeCode       char(1)           NULL,
    DeliveryWarehouseId     int               NOT NULL,
    RequestedDate           date              NOT NULL,
    SupplierEmail           nvarchar(200)     NULL,
    [Language]              char(2)           NOT NULL CONSTRAINT DF_PurchaseOrder_Language DEFAULT ('ro'),
    NoteToSupplier          nvarchar(1000)    NULL,
    InternalNote            nvarchar(1000)    NULL,
    [Status]                tinyint           NOT NULL CONSTRAINT DF_PurchaseOrder_Status DEFAULT (1),
    Revision                smallint          NOT NULL CONSTRAINT DF_PurchaseOrder_Revision DEFAULT (0),
    ConfirmationRequired    bit               NOT NULL CONSTRAINT DF_PurchaseOrder_ConfirmationRequired DEFAULT (0),
    SupplierConfirmationRef nvarchar(100)     NULL,
    ConfirmedAt             datetime2(3)      NULL,
    NetAmount               decimal(19,4)     NOT NULL CONSTRAINT DF_PurchaseOrder_NetAmount DEFAULT (0),
    VatAmount               decimal(19,4)     NOT NULL CONSTRAINT DF_PurchaseOrder_VatAmount DEFAULT (0),
    TotalAmount             decimal(19,4)     NOT NULL CONSTRAINT DF_PurchaseOrder_TotalAmount DEFAULT (0),
    NetAmountRon            decimal(19,4)     NOT NULL CONSTRAINT DF_PurchaseOrder_NetAmountRon DEFAULT (0),
    ApprovedNetAmountRon    decimal(19,4)     NULL,
    RequiredLevel           tinyint           NOT NULL CONSTRAINT DF_PurchaseOrder_RequiredLevel DEFAULT (0),
    CurrentLevel            tinyint           NOT NULL CONSTRAINT DF_PurchaseOrder_CurrentLevel DEFAULT (0),
    SubmittedAt             datetime2(3)      NULL,
    SubmittedBy             int               NULL,
    SentAt                  datetime2(3)      NULL,
    SentBy                  int               NULL,
    ClosedAt                datetime2(3)      NULL,
    CancelledAt             datetime2(3)      NULL,
    CancelReason            nvarchar(500)     NULL,
    CreatedAt               datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseOrder_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy               int               NOT NULL,
    ModifiedAt              datetime2(3)      NULL,
    ModifiedBy              int               NULL,
    RowVersion              rowversion        NOT NULL,
    CONSTRAINT CK_PurchaseOrder_Status CHECK ([Status] IN (1, 2, 3, 4, 5, 6, 9)),
    CONSTRAINT CK_PurchaseOrder_Pct CHECK (AdvancePct BETWEEN 0 AND 100),
    CONSTRAINT CK_PurchaseOrder_Numbered CHECK ([Status] = 1 OR Number IS NOT NULL OR [Status] = 9)
);
GO
CREATE UNIQUE INDEX UX_PurchaseOrder_Number ON purch.PurchaseOrder (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_PurchaseOrder_Status ON purch.PurchaseOrder (CompanyId, [Status]) INCLUDE (PartnerId, NetAmountRon);
CREATE INDEX IX_PurchaseOrder_Partner ON purch.PurchaseOrder (PartnerId, [Status]);
CREATE INDEX IX_PurchaseOrder_Buyer ON purch.PurchaseOrder (BuyerUserId, [Status]);
GO

-- Linia comenzii (A3 3.3). PriceSource: 1 Contract (rezervat), 2 Lista, 3 Ultimul pret, 4 Oferta acceptata, 5 Manual. ConfirmationState: 0 Neconfirmata,
-- 1 Conform, 2 Diferente acceptate, 3 Diferente de decis. IsClosed: linie inchisa manual sau automat (A3.2); o linie nu se sterge dupa numerotare.
CREATE TABLE purch.PurchaseOrderLine (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseOrderLine PRIMARY KEY,
    OrderId            bigint            NOT NULL CONSTRAINT FK_PurchaseOrderLine_Order REFERENCES purch.PurchaseOrder (Id),
    LineNumber             smallint          NOT NULL,
    ItemVariantId      int               NOT NULL CONSTRAINT FK_PurchaseOrderLine_Variant REFERENCES core.ItemVariant (Id),
    UomId              int               NOT NULL CONSTRAINT FK_PurchaseOrderLine_Uom REFERENCES core.UnitOfMeasure (Id),
    Qty                decimal(19,6)     NOT NULL,
    QtyBase            decimal(19,6)     NOT NULL,
    UnitPrice          decimal(19,6)     NOT NULL,
    DiscountPct        decimal(9,4)      NOT NULL CONSTRAINT DF_PurchaseOrderLine_DiscountPct DEFAULT (0),
    PriceSource        tinyint           NOT NULL CONSTRAINT DF_PurchaseOrderLine_PriceSource DEFAULT (5),
    PriceListLineId    int               NULL CONSTRAINT FK_PurchaseOrderLine_PriceListLine REFERENCES purch.SupplierPriceListLine (Id),
    ProposedUnitPrice  decimal(19,6)     NULL,
    PriceReason        nvarchar(500)     NULL,
    VatRateId          int               NOT NULL CONSTRAINT FK_PurchaseOrderLine_VatRate REFERENCES core.VatRate (Id),
    NetAmount          decimal(19,4)     NOT NULL,
    SupplierItemCode   nvarchar(100)     NULL,
    CostCenterId       int               NULL CONSTRAINT FK_PurchaseOrderLine_CostCenter REFERENCES core.DimensionValue (Id),
    ProjectId          int               NULL CONSTRAINT FK_PurchaseOrderLine_Project REFERENCES core.DimensionValue (Id),
    ConfirmedUnitPrice decimal(19,6)     NULL,
    ConfirmationState  tinyint           NOT NULL CONSTRAINT DF_PurchaseOrderLine_ConfirmationState DEFAULT (0),
    IsClosed           bit               NOT NULL CONSTRAINT DF_PurchaseOrderLine_IsClosed DEFAULT (0),
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseOrderLine_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int               NOT NULL,
    ModifiedAt         datetime2(3)      NULL,
    ModifiedBy         int               NULL,
    RowVersion         rowversion        NOT NULL,
    CONSTRAINT UQ_PurchaseOrderLine_LineNo UNIQUE (OrderId, LineNumber),
    CONSTRAINT CK_PurchaseOrderLine_Values CHECK (Qty > 0 AND QtyBase > 0 AND UnitPrice >= 0 AND DiscountPct BETWEEN 0 AND 100),
    CONSTRAINT CK_PurchaseOrderLine_Source CHECK (PriceSource IN (1, 2, 3, 4, 5)),
    CONSTRAINT CK_PurchaseOrderLine_Confirmation CHECK (ConfirmationState IN (0, 1, 2, 3))
);
GO
CREATE INDEX IX_PurchaseOrderLine_Variant ON purch.PurchaseOrderLine (ItemVariantId) INCLUDE (OrderId, QtyBase);
GO

-- Livrarea esalonata (A3 3.3 si 7). ExpectedDate = data confirmata sau, lipsa ei, data ceruta; IsOpen e actualizata de procedurile de stare.
CREATE TABLE purch.PurchaseOrderSchedule (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseOrderSchedule PRIMARY KEY,
    LineId        bigint            NOT NULL CONSTRAINT FK_PurchaseOrderSchedule_Line REFERENCES purch.PurchaseOrderLine (Id),
    Seq           smallint          NOT NULL,
    RequestedDate date              NOT NULL,
    Qty           decimal(19,6)     NOT NULL,
    ConfirmedDate date              NULL,
    ConfirmedQty  decimal(19,6)     NULL,
    ExpectedDate  AS ISNULL(ConfirmedDate, RequestedDate) PERSISTED,
    IsOpen        bit               NOT NULL CONSTRAINT DF_PurchaseOrderSchedule_IsOpen DEFAULT (1),
    CreatedAt     datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseOrderSchedule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy     int               NOT NULL,
    ModifiedAt    datetime2(3)      NULL,
    ModifiedBy    int               NULL,
    RowVersion    rowversion        NOT NULL,
    CONSTRAINT UQ_PurchaseOrderSchedule_Seq UNIQUE (LineId, Seq),
    CONSTRAINT CK_PurchaseOrderSchedule_Qty CHECK (Qty > 0 AND (ConfirmedQty IS NULL OR ConfirmedQty >= 0))
);
GO
CREATE INDEX IX_PurchaseOrderSchedule_Expected ON purch.PurchaseOrderSchedule (ExpectedDate) INCLUDE (LineId, Qty, ConfirmedQty) WHERE IsOpen = 1;
GO
