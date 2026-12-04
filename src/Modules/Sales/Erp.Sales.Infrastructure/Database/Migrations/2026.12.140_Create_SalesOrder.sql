-- Vanzari V3.2 (02.03, V3 3.4–3.6, 3.9, 3.12): comanda de la client (manuala sau din oferta), liniile si livrarile cu data promisa, semnele de credit si
-- avans, inchiderea manuala a restului unei linii si setarile comenzilor. Numarul se aloca la confirmare (seria CV). Gestiunea e a Stocurilor: fara cheie
-- straina intre module (se verifica prin IWarehouseLookup). Totalurile le calculeaza aplicatia (SP-13).

ALTER TABLE sales.SalesSettings ADD
    ReservationHorizonDays     smallint NOT NULL CONSTRAINT DF_SalesSettings_ReservationHorizon DEFAULT (14),
    PromiseHorizonDays         smallint NOT NULL CONSTRAINT DF_SalesSettings_PromiseHorizon DEFAULT (60),
    PickLeadDays               smallint NOT NULL CONSTRAINT DF_SalesSettings_PickLead DEFAULT (1),
    PromiseMode                tinyint  NOT NULL CONSTRAINT DF_SalesSettings_PromiseMode DEFAULT (1),
    DuplicateCustomerRefAction tinyint  NOT NULL CONSTRAINT DF_SalesSettings_DuplicateRef DEFAULT (2),
    CONSTRAINT CK_SalesSettings_Orders CHECK (ReservationHorizonDays >= 0 AND PromiseHorizonDays > 0 AND PickLeadDays >= 0 AND PromiseMode IN (1, 2)
        AND DuplicateCustomerRefAction IN (1, 2));
GO

-- Status: 1 Ciorna · 2 De aprobat · 3 Confirmata · 4 Inchisa · 9 Anulata. CreditHoldReason: 1 limita · 2 restanta · 3 ambele.
CREATE TABLE sales.SalesOrder (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesOrder PRIMARY KEY,
    CompanyId             int            NOT NULL CONSTRAINT FK_SalesOrder_Company REFERENCES core.Company (Id),
    TransactionTypeId     int            NOT NULL CONSTRAINT FK_SalesOrder_Tt REFERENCES core.TransactionType (Id),
    Number                nvarchar(30)   NULL,
    DocDate               date           NOT NULL,
    PartnerId             int            NOT NULL CONSTRAINT FK_SalesOrder_Partner REFERENCES core.Partner (Id),
    DeliveryPointId       int            NULL     CONSTRAINT FK_SalesOrder_DeliveryPoint REFERENCES sales.CustomerDeliveryPoint (Id),
    PayerPartnerId        int            NULL     CONSTRAINT FK_SalesOrder_Payer REFERENCES core.Partner (Id),
    SalesAgentId          int            NULL     CONSTRAINT FK_SalesOrder_Agent REFERENCES sales.SalesAgent (Id),
    SalesChannelId        int            NULL     CONSTRAINT FK_SalesOrder_Channel REFERENCES sales.SalesChannel (Id),
    SourceQuoteId         bigint         NULL     CONSTRAINT FK_SalesOrder_Quote REFERENCES sales.SalesQuote (Id),
    CustomerOrderRef      nvarchar(50)   NULL,
    CustomerOrderDate     date           NULL,
    CurrencyCode          char(3)        NOT NULL CONSTRAINT FK_SalesOrder_Currency REFERENCES core.Currency (Code),
    ExchangeRate          decimal(19,6)  NOT NULL CONSTRAINT DF_SalesOrder_Rate DEFAULT (1),
    PriceListId           int            NULL     CONSTRAINT FK_SalesOrder_PriceList REFERENCES sales.PriceList (Id),
    PriceDate             date           NOT NULL,
    PaymentTermDays       smallint       NOT NULL,
    PaymentMethodId       int            NULL     CONSTRAINT FK_SalesOrder_PaymentMethod REFERENCES core.PaymentMethod (Id),
    ShippingMethodId      int            NULL     CONSTRAINT FK_SalesOrder_Shipping REFERENCES sales.ShippingMethod (Id),
    Incoterm              char(3)        NULL,
    IncotermPlace         nvarchar(100)  NULL,
    WarehouseId           int            NOT NULL,
    RequestedDate         date           NULL,
    AllowPartialDelivery  bit            NOT NULL CONSTRAINT DF_SalesOrder_Partial DEFAULT (1),
    ReservationPriority   tinyint        NOT NULL CONSTRAINT DF_SalesOrder_Priority DEFAULT (5),
    AdvancePct            decimal(9,4)   NOT NULL CONSTRAINT DF_SalesOrder_AdvPct DEFAULT (0),
    AdvanceAmount         decimal(19,4)  NOT NULL CONSTRAINT DF_SalesOrder_AdvAmt DEFAULT (0),
    AdvanceHold           bit            NOT NULL CONSTRAINT DF_SalesOrder_AdvHold DEFAULT (0),
    CreditHold            bit            NOT NULL CONSTRAINT DF_SalesOrder_CreditHold DEFAULT (0),
    CreditHoldReason      tinyint        NULL,
    [Status]              tinyint        NOT NULL CONSTRAINT DF_SalesOrder_Status DEFAULT (1),
    Revision              smallint       NOT NULL CONSTRAINT DF_SalesOrder_Revision DEFAULT (0),
    ListAmount            decimal(19,4)  NOT NULL CONSTRAINT DF_SalesOrder_List DEFAULT (0),
    DiscountAmount        decimal(19,4)  NOT NULL CONSTRAINT DF_SalesOrder_Disc DEFAULT (0),
    NetAmount             decimal(19,4)  NOT NULL CONSTRAINT DF_SalesOrder_Net DEFAULT (0),
    VatAmount             decimal(19,4)  NOT NULL CONSTRAINT DF_SalesOrder_Vat DEFAULT (0),
    TotalAmount           decimal(19,4)  NOT NULL CONSTRAINT DF_SalesOrder_Total DEFAULT (0),
    NetAmountRon          decimal(19,4)  NOT NULL CONSTRAINT DF_SalesOrder_NetRon DEFAULT (0),
    TotalAmountRon        decimal(19,4)  NOT NULL CONSTRAINT DF_SalesOrder_TotalRon DEFAULT (0),
    ApprovedNetAmountRon  decimal(19,4)  NULL,
    ApprovalSourceQuoteId bigint         NULL     CONSTRAINT FK_SalesOrder_ApprovalQuote REFERENCES sales.SalesQuote (Id),
    ConfirmedAt           datetime2(3)   NULL,
    ConfirmedBy           int            NULL,
    NoteToCustomer        nvarchar(1000) NULL,
    NoteToWarehouse       nvarchar(1000) NULL,
    InternalNote          nvarchar(1000) NULL,
    ClosedAt              datetime2(3)   NULL,
    CancelledAt           datetime2(3)   NULL,
    CancelReasonId        int            NULL     CONSTRAINT FK_SalesOrder_CancelReason REFERENCES sales.ReasonCode (Id),
    CancelNote            nvarchar(500)  NULL,
    CreatedAt             datetime2(3)   NOT NULL CONSTRAINT DF_SalesOrder_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy             int            NOT NULL,
    ModifiedAt            datetime2(3)   NULL,
    ModifiedBy            int            NULL,
    RowVersion            rowversion     NOT NULL,
    CONSTRAINT CK_SalesOrder_Status CHECK ([Status] IN (1, 2, 3, 4, 9)),
    CONSTRAINT CK_SalesOrder_Priority CHECK (ReservationPriority BETWEEN 1 AND 9),
    CONSTRAINT CK_SalesOrder_Advance CHECK (AdvancePct BETWEEN 0 AND 100 AND AdvanceAmount >= 0),
    CONSTRAINT CK_SalesOrder_CreditReason CHECK (CreditHoldReason IS NULL OR CreditHoldReason BETWEEN 1 AND 3)
);
CREATE UNIQUE INDEX UX_SalesOrder_Number ON sales.SalesOrder (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_SalesOrder_Status ON sales.SalesOrder (CompanyId, [Status], WarehouseId);
CREATE INDEX IX_SalesOrder_Partner ON sales.SalesOrder (CompanyId, PartnerId, [Status]) INCLUDE (CustomerOrderRef);
CREATE INDEX IX_SalesOrder_CreditHold ON sales.SalesOrder (CompanyId, PartnerId, [Status]) WHERE CreditHold = 1;
CREATE INDEX IX_SalesOrder_Quote ON sales.SalesOrder (SourceQuoteId) WHERE SourceQuoteId IS NOT NULL;
GO

-- LineKind: 1 Articol · 2 Text. Restul inchis manual (ClosedQtyBase, motiv de tip 2) iese din cererea deschisa si din rezervare.
CREATE TABLE sales.SalesOrderLine (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesOrderLine PRIMARY KEY,
    SalesOrderId      bigint         NOT NULL CONSTRAINT FK_SalesOrderLine_Order REFERENCES sales.SalesOrder (Id),
    [LineNo]          smallint       NOT NULL,
    LineKind          tinyint        NOT NULL CONSTRAINT DF_SalesOrderLine_Kind DEFAULT (1),
    ItemVariantId     int            NULL     CONSTRAINT FK_SalesOrderLine_Variant REFERENCES core.ItemVariant (Id),
    UomId             int            NULL     CONSTRAINT FK_SalesOrderLine_Uom REFERENCES core.UnitOfMeasure (Id),
    Qty               decimal(19,6)  NULL,
    QtyBase           decimal(19,6)  NULL,
    [Description]     nvarchar(1000) NULL,
    ListPrice         decimal(19,6)  NULL,
    PriceListId       int            NULL,
    PriceListLineId   bigint         NULL,
    UnitPrice         decimal(19,6)  NULL,
    ManualDiscountPct decimal(9,4)   NOT NULL CONSTRAINT DF_SalesOrderLine_Discount DEFAULT (0),
    IsPriceOverridden bit            NOT NULL CONSTRAINT DF_SalesOrderLine_Override DEFAULT (0),
    VatRateId         int            NULL     CONSTRAINT FK_SalesOrderLine_Vat REFERENCES core.VatRate (Id),
    VatPercent        decimal(9,4)   NULL,
    NetAmount         decimal(19,4)  NOT NULL CONSTRAINT DF_SalesOrderLine_Net DEFAULT (0),
    VatAmount         decimal(19,4)  NOT NULL CONSTRAINT DF_SalesOrderLine_VatAmt DEFAULT (0),
    WarehouseId       int            NULL,
    QuoteLineId       bigint         NULL     CONSTRAINT FK_SalesOrderLine_QuoteLine REFERENCES sales.SalesQuoteLine (Id),
    CustomerItemCode  nvarchar(50)   NULL,
    MinShelfLifeDays  smallint       NULL,
    ClosedQtyBase     decimal(19,6)  NOT NULL CONSTRAINT DF_SalesOrderLine_Closed DEFAULT (0),
    ClosedReasonId    int            NULL     CONSTRAINT FK_SalesOrderLine_ClosedReason REFERENCES sales.ReasonCode (Id),
    ClosedAt          datetime2(3)   NULL,
    ClosedBy          int            NULL,
    CONSTRAINT UQ_SalesOrderLine UNIQUE (SalesOrderId, [LineNo]),
    CONSTRAINT CK_SalesOrderLine_Kind CHECK ((LineKind = 1 AND ItemVariantId IS NOT NULL AND UomId IS NOT NULL AND Qty > 0 AND QtyBase > 0)
                                          OR (LineKind = 2 AND ItemVariantId IS NULL AND Qty IS NULL AND [Description] IS NOT NULL)),
    CONSTRAINT CK_SalesOrderLine_Closed CHECK (ClosedQtyBase >= 0 AND (ClosedQtyBase = 0 OR ClosedReasonId IS NOT NULL))
);
CREATE INDEX IX_SalesOrderLine_Variant ON sales.SalesOrderLine (ItemVariantId, WarehouseId) INCLUDE (SalesOrderId, QtyBase) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_SalesOrderLine_QuoteLine ON sales.SalesOrderLine (QuoteLineId) WHERE QuoteLineId IS NOT NULL;
GO

-- Livrarile: data ceruta, cantitatea (UM liniei si de baza), data promisa calculata sau scrisa de mana (cu drept), data de risc si semnul „in orizontul
-- rezervarii ferme”. Cantitatile livrate si pregatite vin din legaturile V4 (nu se stocheaza).
CREATE TABLE sales.SalesOrderSchedule (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesOrderSchedule PRIMARY KEY,
    LineId                 bigint        NOT NULL CONSTRAINT FK_SalesOrderSchedule_Line REFERENCES sales.SalesOrderLine (Id),
    Seq                    smallint      NOT NULL,
    RequestedDate          date          NOT NULL,
    Qty                    decimal(19,6) NOT NULL,
    QtyBase                decimal(19,6) NOT NULL,
    PromisedDate           date          NULL,
    IsPromiseManual        bit           NOT NULL CONSTRAINT DF_SalesOrderSchedule_Manual DEFAULT (0),
    PromiseCalculatedAt    datetime2(3)  NULL,
    PromiseRiskDate        date          NULL,
    IsInReservationHorizon bit           NOT NULL CONSTRAINT DF_SalesOrderSchedule_Horizon DEFAULT (0),
    CONSTRAINT UQ_SalesOrderSchedule UNIQUE (LineId, Seq),
    CONSTRAINT CK_SalesOrderSchedule_Qty CHECK (Qty > 0 AND QtyBase > 0)
);
CREATE INDEX IX_SalesOrderSchedule_Promised ON sales.SalesOrderSchedule (PromisedDate) INCLUDE (LineId, QtyBase);
CREATE INDEX IX_SalesOrderSchedule_Horizon ON sales.SalesOrderSchedule (RequestedDate) INCLUDE (LineId) WHERE IsInReservationHorizon = 0;
GO
