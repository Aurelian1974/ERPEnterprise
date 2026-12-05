-- Vanzari V6.1 (02.03, V6 3.1–3.8, 7): politica de retur, returul de la client (RC-AV, RC-MAN) cu liniile si loturile lui, nota de credit ca factura cu
-- IsReversal = 1 (FS-FV, FS-RC, FS-RED) cu referintele la factura initiala, aprobarea notelor de credit (SalesApprovalRule tipul 3) si setarile V6.
-- Decontul de rabat (RebateSettlement) vine cu acordurile de rabat din V2.2; returul ambalajelor SGR (RC-SGR) vine cu liniile de garantie de pe documente.

-- Politica de retur (V6 3.6). CreditMode: 1 nota pe retur · 2 note adunate pe client. Motivele acceptate sunt in ReturnPolicyReason; fara randuri = toate.
CREATE TABLE sales.ReturnPolicy (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReturnPolicy PRIMARY KEY,
    CompanyId         int           NOT NULL CONSTRAINT FK_ReturnPolicy_Company REFERENCES core.Company (Id),
    Code              nvarchar(20)  NOT NULL,
    Name              nvarchar(100) NOT NULL,
    MaxDays           smallint      NOT NULL CONSTRAINT DF_ReturnPolicy_MaxDays DEFAULT (30),
    RequiresApproval  bit           NOT NULL CONSTRAINT DF_ReturnPolicy_RequiresApproval DEFAULT (0),
    ApprovalValidDays smallint      NOT NULL CONSTRAINT DF_ReturnPolicy_ApprovalValidDays DEFAULT (14),
    RestockingFeePct  decimal(9,4)  NOT NULL CONSTRAINT DF_ReturnPolicy_Fee DEFAULT (0),
    CreditMode        tinyint       NOT NULL CONSTRAINT DF_ReturnPolicy_CreditMode DEFAULT (1),
    IsDefault         bit           NOT NULL CONSTRAINT DF_ReturnPolicy_IsDefault DEFAULT (0),
    IsActive          bit           NOT NULL CONSTRAINT DF_ReturnPolicy_IsActive DEFAULT (1),
    CreatedAt         datetime2(3)  NOT NULL CONSTRAINT DF_ReturnPolicy_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int           NOT NULL,
    ModifiedAt        datetime2(3)  NULL,
    ModifiedBy        int           NULL,
    RowVersion        rowversion    NOT NULL,
    CodeKey           AS UPPER(Code) PERSISTED,
    CONSTRAINT CK_ReturnPolicy CHECK (MaxDays BETWEEN 0 AND 3650 AND ApprovalValidDays BETWEEN 1 AND 365 AND RestockingFeePct BETWEEN 0 AND 100
        AND CreditMode IN (1, 2))
);
CREATE UNIQUE INDEX UX_ReturnPolicy_Code ON sales.ReturnPolicy (CompanyId, CodeKey);
CREATE UNIQUE INDEX UX_ReturnPolicy_Default ON sales.ReturnPolicy (CompanyId) WHERE IsDefault = 1;
GO

CREATE TABLE sales.ReturnPolicyReason (
    PolicyId int NOT NULL CONSTRAINT FK_ReturnPolicyReason_Policy REFERENCES sales.ReturnPolicy (Id) ON DELETE CASCADE,
    ReasonId int NOT NULL CONSTRAINT FK_ReturnPolicyReason_Reason REFERENCES sales.ReasonCode (Id),
    CONSTRAINT PK_ReturnPolicyReason PRIMARY KEY (PolicyId, ReasonId)
);
CREATE INDEX IX_ReturnPolicyReason_Reason ON sales.ReturnPolicyReason (ReasonId);
GO

ALTER TABLE sales.CustomerTerms ADD CONSTRAINT FK_CustomerTerms_ReturnPolicy FOREIGN KEY (ReturnPolicyId) REFERENCES sales.ReturnPolicy (Id);
GO
CREATE INDEX IX_CustomerTerms_ReturnPolicy ON sales.CustomerTerms (ReturnPolicyId) WHERE ReturnPolicyId IS NOT NULL;
GO

ALTER TABLE sales.CustomerGroup ADD ReturnPolicyId int NULL CONSTRAINT FK_CustomerGroup_ReturnPolicy REFERENCES sales.ReturnPolicy (Id);
GO
CREATE INDEX IX_CustomerGroup_ReturnPolicy ON sales.CustomerGroup (ReturnPolicyId) WHERE ReturnPolicyId IS NOT NULL;
GO

-- Returul (V6 3.1). Status: 1 Ciorna · 2 Aprobat (autorizat) · 3 Receptionat · 5 Verificat · 4 Inchis · 9 Anulat. WarehouseId = gestiunea de retur care
-- primeste marfa; TargetWarehouseId = gestiunea vandabila (a avizului) in care se repune. Numarul (seria RC, nefiscala) se aloca la prima salvare: e
-- numarul comunicat clientului. Gestiunile sunt ale Stocurilor (fara cheie straina).
CREATE TABLE sales.CustomerReturn (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_CustomerReturn PRIMARY KEY,
    CompanyId          int            NOT NULL CONSTRAINT FK_CR_Company REFERENCES core.Company (Id),
    TransactionTypeId  int            NOT NULL CONSTRAINT FK_CR_Tt REFERENCES core.TransactionType (Id),
    NumberSeriesId     int            NULL     CONSTRAINT FK_CR_Series REFERENCES core.NumberSeries (Id),
    Number             nvarchar(30)   NOT NULL,
    DocDate            date           NOT NULL,
    PartnerId          int            NOT NULL CONSTRAINT FK_CR_Partner REFERENCES core.Partner (Id),
    DeliveryPointId    int            NULL     CONSTRAINT FK_CR_DeliveryPoint REFERENCES sales.CustomerDeliveryPoint (Id),
    DeliveryNoteId     bigint         NULL     CONSTRAINT FK_CR_Note REFERENCES sales.SalesDeliveryNote (Id),
    CustomerDocRef     nvarchar(50)   NULL,
    CustomerDocDate    date           NULL,
    WarehouseId        int            NOT NULL,
    TargetWarehouseId  int            NOT NULL,
    DepotId            int            NULL,
    ReasonId           int            NOT NULL CONSTRAINT FK_CR_Reason REFERENCES sales.ReasonCode (Id),
    ReasonNote         nvarchar(500)  NULL,
    ComplaintRef       nvarchar(50)   NULL,
    RequiresPickup     bit            NOT NULL CONSTRAINT DF_CR_Pickup DEFAULT (0),
    PickupPlanId       bigint         NULL,
    ReturnPolicyId     int            NULL     CONSTRAINT FK_CR_Policy REFERENCES sales.ReturnPolicy (Id),
    PolicyOverride     bit            NOT NULL CONSTRAINT DF_CR_Override DEFAULT (0),
    CurrencyCode       char(3)        NOT NULL CONSTRAINT FK_CR_Currency REFERENCES core.Currency (Code),
    QualityCheck       bit            NOT NULL CONSTRAINT DF_CR_QualityCheck DEFAULT (1),
    [Status]           tinyint        NOT NULL CONSTRAINT DF_CR_Status DEFAULT (1),
    ApprovedAt         datetime2(3)   NULL,
    ApprovedBy         int            NULL,
    ApprovalValidUntil date           NULL,
    ReceivedAt         datetime2(3)   NULL,
    ReceivedBy         int            NULL,
    VerifiedAt         datetime2(3)   NULL,
    ClosedAt           datetime2(3)   NULL,
    CreditNoteId       bigint         NULL     CONSTRAINT FK_CR_Credit REFERENCES sales.SalesInvoice (Id),
    CostAmountRon      decimal(19,4)  NOT NULL CONSTRAINT DF_CR_Cost DEFAULT (0),
    Notes              nvarchar(1000) NULL,
    CreatedAt          datetime2(3)   NOT NULL CONSTRAINT DF_CR_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int            NOT NULL,
    ModifiedAt         datetime2(3)   NULL,
    ModifiedBy         int            NULL,
    RowVersion         rowversion     NOT NULL,
    NumberKey          AS UPPER(Number) PERSISTED,
    CONSTRAINT CK_CR_Status CHECK ([Status] IN (1, 2, 3, 4, 5, 9))
);
CREATE UNIQUE INDEX UX_CR_Number ON sales.CustomerReturn (CompanyId, NumberSeriesId, Number);
CREATE INDEX IX_CR_Status ON sales.CustomerReturn (CompanyId, [Status], DocDate);
CREATE INDEX IX_CR_Partner ON sales.CustomerReturn (CompanyId, PartnerId, DocDate);
CREATE INDEX IX_CR_Note ON sales.CustomerReturn (DeliveryNoteId) WHERE DeliveryNoteId IS NOT NULL;
CREATE INDEX IX_CR_NumberKey ON sales.CustomerReturn (CompanyId, NumberKey);
GO

-- Linia returului. Cantitatile sunt in UM de baza a articolului. Disposition: 1 repune in stoc · 2 casare · 3 retur la furnizor · 4 reparatie · 5 in
-- asteptare. UninvoicedQty = partea acoperita din restul nefacturat al avizului (V6 regula 6): scade restul de facturat al avizului si nu se crediteaza.
CREATE TABLE sales.CustomerReturnLine (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_CustomerReturnLine PRIMARY KEY,
    ReturnId           bigint         NOT NULL CONSTRAINT FK_CusRetL_Return REFERENCES sales.CustomerReturn (Id),
    [LineNo]           smallint       NOT NULL,
    DeliveryNoteLineId bigint         NULL     CONSTRAINT FK_CusRetL_NoteLine REFERENCES sales.SalesDeliveryNoteLine (Id),
    ItemVariantId      int            NOT NULL CONSTRAINT FK_CusRetL_Variant REFERENCES core.ItemVariant (Id),
    UomId              int            NOT NULL CONSTRAINT FK_CusRetL_Uom REFERENCES core.UnitOfMeasure (Id),
    QtyAnnounced       decimal(19,6)  NOT NULL,
    QtyReceived        decimal(19,6)  NOT NULL CONSTRAINT DF_CusRetL_Received DEFAULT (0),
    ReasonId           int            NULL     CONSTRAINT FK_CusRetL_Reason REFERENCES sales.ReasonCode (Id),
    Disposition        tinyint        NOT NULL CONSTRAINT DF_CusRetL_Disposition DEFAULT (5),
    DispositionQty     decimal(19,6)  NULL,
    DispositionBy      int            NULL,
    DispositionAt      datetime2(3)   NULL,
    DispositionNote    nvarchar(300)  NULL,
    CreditQty          decimal(19,6)  NOT NULL CONSTRAINT DF_CusRetL_Credit DEFAULT (0),
    UninvoicedQty      decimal(19,6)  NOT NULL CONSTRAINT DF_CusRetL_Uninvoiced DEFAULT (0),
    UnitPrice          decimal(19,6)  NOT NULL,
    DiscountPct        decimal(9,4)   NOT NULL CONSTRAINT DF_CusRetL_Discount DEFAULT (0),
    VatRateId          int            NOT NULL CONSTRAINT FK_CusRetL_Vat REFERENCES core.VatRate (Id),
    VatPercent         decimal(9,4)   NOT NULL,
    UnitCostRon        decimal(19,6)  NULL,
    CostAmountRon      decimal(19,4)  NULL,
    CONSTRAINT UQ_CusRetL UNIQUE (ReturnId, [LineNo]),
    CONSTRAINT CK_CusRetL_Qty CHECK (QtyAnnounced > 0 AND QtyReceived >= 0 AND CreditQty >= 0 AND UninvoicedQty >= 0 AND CreditQty + UninvoicedQty <= QtyReceived),
    CONSTRAINT CK_CusRetL_Disposition CHECK (Disposition BETWEEN 1 AND 5 AND (Disposition = 5 OR DispositionQty IS NOT NULL))
);
CREATE INDEX IX_CusRetL_NoteLine ON sales.CustomerReturnLine (DeliveryNoteLineId) INCLUDE (ReturnId, QtyReceived, UninvoicedQty) WHERE DeliveryNoteLineId IS NOT NULL;
CREATE INDEX IX_CusRetL_Variant ON sales.CustomerReturnLine (ItemVariantId);
GO

-- Lotul liniei (LotId gol = articol fara lot): la returul din aviz, lotul si costul iesirii initiale (DeliveryNoteLotId, 52705).
CREATE TABLE sales.CustomerReturnLot (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_CustomerReturnLot PRIMARY KEY,
    LineId            bigint         NOT NULL CONSTRAINT FK_CRLot_Line REFERENCES sales.CustomerReturnLine (Id) ON DELETE CASCADE,
    DeliveryNoteLotId bigint         NULL     CONSTRAINT FK_CRLot_NoteLot REFERENCES sales.SalesDeliveryNoteLot (Id),
    LotId             int            NULL,
    SerialId          int            NULL,
    QtyBase           decimal(19,6)  NOT NULL,
    UnitCostRon       decimal(19,6)  NULL,
    StockMovementId   bigint         NULL,
    CONSTRAINT CK_CRLot_Qty CHECK (QtyBase > 0)
);
CREATE INDEX IX_CRLot_Line ON sales.CustomerReturnLot (LineId);
CREATE INDEX IX_CRLot_Lot ON sales.CustomerReturnLot (LotId) WHERE LotId IS NOT NULL;
CREATE INDEX IX_CRLot_NoteLot ON sales.CustomerReturnLot (DeliveryNoteLotId) INCLUDE (QtyBase) WHERE DeliveryNoteLotId IS NOT NULL;
GO

-- Nota de credit (V6 3.3): factura cu IsReversal = 1. CreditKind: 1 storno integral · 2 storno partial pe linii · 3 retur (FS-RC) · 4 diferenta de pret ·
-- 5 rabat pe rulaj · 6 bonus comercial pe valoare · 7 garantie SGR. ApprovalStatus: gol fara aprobare · 1 de aprobat · 2 aprobata · 3 respinsa.
-- CreditPeriodFrom/To = perioada facturilor de referinta a reducerii pe valoare (e-Factura BG-14). ReplacesInvoiceId: pe factura noua din „storno si
-- refacturare”, factura pe care o inlocuieste.
ALTER TABLE sales.SalesInvoice ADD
    IsReversal            bit           NOT NULL CONSTRAINT DF_SI_IsReversal DEFAULT (0),
    CreditKind            tinyint       NULL,
    ReversedInvoiceId     bigint        NULL CONSTRAINT FK_SI_Reversed REFERENCES sales.SalesInvoice (Id),
    ReasonId              int           NULL CONSTRAINT FK_SI_Reason REFERENCES sales.ReasonCode (Id),
    ReasonNote            nvarchar(500) NULL,
    CustomerReturnId      bigint        NULL CONSTRAINT FK_SI_Return REFERENCES sales.CustomerReturn (Id),
    CreditPeriodFrom      date          NULL,
    CreditPeriodTo        date          NULL,
    RebateSettlementId    bigint        NULL,
    ReplacesInvoiceId     bigint        NULL CONSTRAINT FK_SI_Replaces REFERENCES sales.SalesInvoice (Id),
    ApprovalStatus        tinyint       NULL,
    RequiredApprovalLevel tinyint       NULL,
    ApprovalRequestedBy   int           NULL,
    ApprovalRequestedAt   datetime2(3)  NULL,
    ApprovedBy            int           NULL,
    ApprovedAt            datetime2(3)  NULL;
GO

ALTER TABLE sales.SalesInvoice ADD
    CONSTRAINT CK_SI_Credit CHECK ((IsReversal = 0 AND CreditKind IS NULL) OR (IsReversal = 1 AND CreditKind BETWEEN 1 AND 7 AND TotalAmount <= 0)),
    CONSTRAINT CK_SI_CreditPeriod CHECK (CreditPeriodFrom IS NULL OR (CreditPeriodTo IS NOT NULL AND CreditPeriodTo >= CreditPeriodFrom)),
    CONSTRAINT CK_SI_Approval CHECK (ApprovalStatus IS NULL OR ApprovalStatus IN (1, 2, 3));
GO
CREATE INDEX IX_SI_Reversed ON sales.SalesInvoice (ReversedInvoiceId) WHERE ReversedInvoiceId IS NOT NULL;
CREATE INDEX IX_SI_Return ON sales.SalesInvoice (CustomerReturnId) WHERE CustomerReturnId IS NOT NULL;
CREATE INDEX IX_SI_Replaces ON sales.SalesInvoice (ReplacesInvoiceId) WHERE ReplacesInvoiceId IS NOT NULL;
CREATE INDEX IX_SI_CreditApproval ON sales.SalesInvoice (CompanyId, ApprovalStatus) WHERE ApprovalStatus = 1;
GO

-- Linia notei: SourceKind 7 linie de factura stornata (sau diferenta de pret pe linie) · 8 linie de retur · 9 reducere pe valoare. Cantitatea e negativa;
-- pretul ramane pozitiv.
ALTER TABLE sales.SalesInvoiceLine ADD
    OriginalInvoiceLineId bigint NULL CONSTRAINT FK_SIL_OriginalLine REFERENCES sales.SalesInvoiceLine (Id),
    OriginalInvoiceId     bigint NULL CONSTRAINT FK_SIL_OriginalInvoice REFERENCES sales.SalesInvoice (Id),
    ReturnLineId          bigint NULL CONSTRAINT FK_SIL_ReturnLine REFERENCES sales.CustomerReturnLine (Id);
GO

ALTER TABLE sales.SalesInvoiceLine DROP CONSTRAINT CK_SIL_Kind, CK_SIL_Source, CK_SIL_Qty;
GO

ALTER TABLE sales.SalesInvoiceLine ADD
    CONSTRAINT CK_SIL_Kind CHECK (SourceKind BETWEEN 1 AND 9),
    CONSTRAINT CK_SIL_Source CHECK ((SourceKind = 1 AND DeliveryNoteLineId IS NOT NULL) OR (SourceKind = 2 AND SalesOrderLineId IS NOT NULL)
        OR (SourceKind = 3 AND BillingPlanLineId IS NOT NULL) OR (SourceKind = 4 AND ConsignmentReportLineId IS NOT NULL) OR SourceKind = 5
        OR (SourceKind = 6 AND AdvanceInvoiceId IS NOT NULL) OR (SourceKind = 7 AND OriginalInvoiceLineId IS NOT NULL)
        OR (SourceKind = 8 AND ReturnLineId IS NOT NULL) OR SourceKind = 9),
    CONSTRAINT CK_SIL_Qty CHECK ((SourceKind IN (6, 7, 8, 9) OR (Qty > 0 AND QtyBase > 0)) AND UnitPrice >= 0);
GO
CREATE INDEX IX_SIL_OriginalLine ON sales.SalesInvoiceLine (OriginalInvoiceLineId) INCLUDE (InvoiceId, QtyBase, NetAmount, VatAmount)
    WHERE OriginalInvoiceLineId IS NOT NULL;
CREATE INDEX IX_SIL_OriginalInvoice ON sales.SalesInvoiceLine (OriginalInvoiceId) WHERE OriginalInvoiceId IS NOT NULL;
CREATE INDEX IX_SIL_ReturnLine ON sales.SalesInvoiceLine (ReturnLineId) WHERE ReturnLineId IS NOT NULL;
GO

-- Scadenta notei de credit are suma negativa.
ALTER TABLE sales.SalesInvoiceDueDate DROP CONSTRAINT CK_SIDD_Amount;
GO
ALTER TABLE sales.SalesInvoiceDueDate ADD CONSTRAINT CK_SIDD_Amount CHECK (Amount <> 0);
GO

-- Jurnalul aprobarilor primeste nota de credit (DocumentType 7).
ALTER TABLE sales.SalesApproval DROP CONSTRAINT CK_SalesApproval;
GO
ALTER TABLE sales.SalesApproval ADD CONSTRAINT CK_SalesApproval CHECK (DocumentType IN (1, 2, 7) AND [Action] IN (1, 2, 3));
GO

-- Setarile V6 (V6 3.8, completare la V1 3.9).
ALTER TABLE sales.SalesSettings ADD
    ReturnQualityCheck    bit      NOT NULL CONSTRAINT DF_SalesSettings_ReturnQualityCheck DEFAULT (1),
    CreditNoteSeriesId    int      NULL     CONSTRAINT FK_SalesSettings_CreditSeries REFERENCES core.NumberSeries (Id),
    AutoCreditOnReturn    bit      NOT NULL CONSTRAINT DF_SalesSettings_AutoCredit DEFAULT (1),
    RebateSettlementDay   tinyint  NOT NULL CONSTRAINT DF_SalesSettings_RebateDay DEFAULT (3),
    SgrReturnLookbackDays smallint NOT NULL CONSTRAINT DF_SalesSettings_SgrLookback DEFAULT (365),
    CreditRulesSeeded     bit      NOT NULL CONSTRAINT DF_SalesSettings_CreditRulesSeeded DEFAULT (0),
    CONSTRAINT CK_SalesSettings_V6 CHECK (RebateSettlementDay BETWEEN 1 AND 28 AND SgrReturnLookbackDays BETWEEN 1 AND 3650);
GO
