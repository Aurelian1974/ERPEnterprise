-- Vanzari V4.1 (02.03, V4 3.2, 3.3, 3.8, 7): avizul de insotire a marfii (AV-CV din comanda, AV-MAN fara comanda) si stornarea avizului nefacturat
-- (AV-STO, document separat cu IsReversal = 1, validat direct). Numarul fiscal se aloca la validare (seria Sales.DeliveryNote). Gestiunea, loturile, seriile
-- si miscarile de stoc sunt ale Stocurilor: fara chei straine intre module (se verifica prin IWarehouseLookup si IStockLedger). Planul de livrare,
-- dispozitia, e-Transport si consignatia vin cu V4.2; coloanele lor de pe aviz (vehicul, UIT) exista deja, ca avizul sa nu se mai schimbe.

-- Status: 1 Ciorna · 3 Validat · 6 Plecat · 7 Livrat · 4 Inchis (facturat integral) · 8 Stornat integral · 9 Anulat (nefolosit: ciorna se sterge).
-- ETransportStatus: 0 Nu e cazul · 1 Necesar · 2 Cerut · 3 Obtinut · 4 Respins · 5 Anulat · 6 Inchis.
CREATE TABLE sales.SalesDeliveryNote (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesDeliveryNote PRIMARY KEY,
    CompanyId          int            NOT NULL CONSTRAINT FK_SDN_Company REFERENCES core.Company (Id),
    TransactionTypeId  int            NOT NULL CONSTRAINT FK_SDN_Tt REFERENCES core.TransactionType (Id),
    Number             nvarchar(30)   NULL,
    DocDate            date           NOT NULL,
    IsInvoiceDelivery  bit            NOT NULL CONSTRAINT DF_SDN_InvDel DEFAULT (0),
    IsReversal         bit            NOT NULL CONSTRAINT DF_SDN_IsReversal DEFAULT (0),
    ReversalOfId       bigint         NULL     CONSTRAINT FK_SDN_ReversalOf REFERENCES sales.SalesDeliveryNote (Id),
    ReasonId           int            NULL     CONSTRAINT FK_SDN_Reason REFERENCES sales.ReasonCode (Id),
    ReasonNote         nvarchar(500)  NULL,
    PartnerId          int            NOT NULL CONSTRAINT FK_SDN_Partner REFERENCES core.Partner (Id),
    DeliveryPointId    int            NULL     CONSTRAINT FK_SDN_DeliveryPoint REFERENCES sales.CustomerDeliveryPoint (Id),
    PayerPartnerId     int            NULL     CONSTRAINT FK_SDN_Payer REFERENCES core.Partner (Id),
    WarehouseId        int            NOT NULL,
    DepotId            int            NULL,
    CustomerOrderRef   nvarchar(50)   NULL,
    CurrencyCode       char(3)        NOT NULL CONSTRAINT FK_SDN_Currency REFERENCES core.Currency (Code),
    ExchangeRate       decimal(19,6)  NOT NULL CONSTRAINT DF_SDN_Rate DEFAULT (1),
    ShippingMethodId   int            NULL     CONSTRAINT FK_SDN_Shipping REFERENCES sales.ShippingMethod (Id),
    CarrierPartnerId   int            NULL     CONSTRAINT FK_SDN_Carrier REFERENCES core.Partner (Id),
    VehicleNo          nvarchar(15)   NULL,
    TrailerNo          nvarchar(15)   NULL,
    DriverName         nvarchar(100)  NULL,
    DelegateName       nvarchar(100)  NULL,
    DelegateIdDocument nvarchar(30)   NULL,
    DispatchAt         datetime2(0)   NULL,
    PackagesCount      smallint       NULL,
    NetWeightKg        decimal(19,3)  NOT NULL CONSTRAINT DF_SDN_NetKg DEFAULT (0),
    GrossWeightKg      decimal(19,3)  NOT NULL CONSTRAINT DF_SDN_GrossKg DEFAULT (0),
    ETransportStatus   tinyint        NOT NULL CONSTRAINT DF_SDN_Et DEFAULT (0),
    Uit                varchar(20)    NULL,
    UitValidUntil      date           NULL,
    NetAmount          decimal(19,4)  NOT NULL CONSTRAINT DF_SDN_Net DEFAULT (0),
    VatAmount          decimal(19,4)  NOT NULL CONSTRAINT DF_SDN_Vat DEFAULT (0),
    TotalAmount        decimal(19,4)  NOT NULL CONSTRAINT DF_SDN_Total DEFAULT (0),
    NetAmountRon       decimal(19,4)  NOT NULL CONSTRAINT DF_SDN_NetRon DEFAULT (0),
    VatAmountRon       decimal(19,4)  NOT NULL CONSTRAINT DF_SDN_VatRon DEFAULT (0),
    TotalAmountRon     decimal(19,4)  NOT NULL CONSTRAINT DF_SDN_TotalRon DEFAULT (0),
    CostAmountRon      decimal(19,4)  NOT NULL CONSTRAINT DF_SDN_Cost DEFAULT (0),
    PrintValues        bit            NOT NULL CONSTRAINT DF_SDN_PrintValues DEFAULT (1),
    [Status]           tinyint        NOT NULL CONSTRAINT DF_SDN_Status DEFAULT (1),
    NoteToCustomer     nvarchar(1000) NULL,
    CreatedAt          datetime2(3)   NOT NULL CONSTRAINT DF_SDN_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int            NOT NULL,
    ModifiedAt         datetime2(3)   NULL,
    ModifiedBy         int            NULL,
    ValidatedAt        datetime2(3)   NULL,
    ValidatedBy        int            NULL,
    RowVersion         rowversion     NOT NULL,
    CONSTRAINT CK_SDN_Status CHECK ([Status] IN (1, 3, 4, 6, 7, 8, 9)),
    CONSTRAINT CK_SDN_Et CHECK (ETransportStatus BETWEEN 0 AND 6),
    CONSTRAINT CK_SDN_Number CHECK ([Status] IN (1, 9) OR Number IS NOT NULL OR IsInvoiceDelivery = 1),
    CONSTRAINT CK_SDN_Uit CHECK (ETransportStatus <> 3 OR (Uit IS NOT NULL AND UitValidUntil IS NOT NULL)),
    CONSTRAINT CK_SDN_Reversal CHECK ((IsReversal = 0 AND ReversalOfId IS NULL) OR (IsReversal = 1 AND ReversalOfId IS NOT NULL AND [Status] = 3))
);
CREATE UNIQUE INDEX UX_SDN_Number ON sales.SalesDeliveryNote (CompanyId, Number) WHERE Number IS NOT NULL AND IsInvoiceDelivery = 0;
CREATE INDEX IX_SDN_Status ON sales.SalesDeliveryNote (CompanyId, [Status], DocDate);
CREATE INDEX IX_SDN_Uninvoiced ON sales.SalesDeliveryNote (CompanyId, PartnerId, [Status]) INCLUDE (TotalAmountRon, IsReversal) WHERE [Status] IN (3, 6, 7);
CREATE INDEX IX_SDN_ReversalOf ON sales.SalesDeliveryNote (ReversalOfId) WHERE ReversalOfId IS NOT NULL;
GO

-- Linia: pretul, discountul si TVA-ul copiate din linia comenzii (V2 regula 8), proportional cu cantitatea; la AV-MAN din motorul de pret. Linia stornarii
-- (ReversalOfLineId) are cantitatea si valorile pozitive; semnul il da IsReversal din antet. Costul vine de la Stocuri dupa validare.
CREATE TABLE sales.SalesDeliveryNoteLine (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesDeliveryNoteLine PRIMARY KEY,
    DeliveryNoteId   bigint         NOT NULL CONSTRAINT FK_SDNL_Note REFERENCES sales.SalesDeliveryNote (Id),
    [LineNo]         smallint       NOT NULL,
    SalesOrderLineId bigint         NULL     CONSTRAINT FK_SDNL_OrderLine REFERENCES sales.SalesOrderLine (Id),
    ReversalOfLineId bigint         NULL     CONSTRAINT FK_SDNL_ReversalOf REFERENCES sales.SalesDeliveryNoteLine (Id),
    ItemVariantId    int            NOT NULL CONSTRAINT FK_SDNL_Variant REFERENCES core.ItemVariant (Id),
    UomId            int            NOT NULL CONSTRAINT FK_SDNL_Uom REFERENCES core.UnitOfMeasure (Id),
    Qty              decimal(19,6)  NOT NULL,
    QtyBase          decimal(19,6)  NOT NULL,
    ListPrice        decimal(19,6)  NULL,
    UnitPrice        decimal(19,6)  NOT NULL,
    DiscountPct      decimal(9,4)   NOT NULL CONSTRAINT DF_SDNL_Discount DEFAULT (0),
    VatRateId        int            NOT NULL CONSTRAINT FK_SDNL_Vat REFERENCES core.VatRate (Id),
    VatPercent       decimal(9,4)   NOT NULL,
    NetAmount        decimal(19,4)  NOT NULL,
    VatAmount        decimal(19,4)  NOT NULL,
    NetAmountRon     decimal(19,4)  NOT NULL,
    VatAmountRon     decimal(19,4)  NOT NULL,
    UnitCostRon      decimal(19,6)  NULL,
    CostAmountRon    decimal(19,4)  NULL,
    CustomerItemCode nvarchar(50)   NULL,
    MinShelfLifeDays smallint       NULL,
    CONSTRAINT UQ_SDNL UNIQUE (DeliveryNoteId, [LineNo]),
    CONSTRAINT CK_SDNL_Qty CHECK (Qty > 0 AND QtyBase > 0 AND UnitPrice >= 0)
);
CREATE INDEX IX_SDNL_OrderLine ON sales.SalesDeliveryNoteLine (SalesOrderLineId) INCLUDE (DeliveryNoteId, QtyBase) WHERE SalesOrderLineId IS NOT NULL;
CREATE INDEX IX_SDNL_ReversalOf ON sales.SalesDeliveryNoteLine (ReversalOfLineId) INCLUDE (QtyBase) WHERE ReversalOfLineId IS NOT NULL;
GO

-- Loturile liniei: cele alese in ciorna sau propuse FEFO la validare (S4), cu miscarea de stoc si costul ei. Linia de articol fara lot are un rand cu LotId gol.
CREATE TABLE sales.SalesDeliveryNoteLot (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesDeliveryNoteLot PRIMARY KEY,
    LineId           bigint         NOT NULL CONSTRAINT FK_SDNLot_Line REFERENCES sales.SalesDeliveryNoteLine (Id),
    LotId            int            NULL,
    SerialId         int            NULL,
    LotCode          nvarchar(50)   NULL,
    ExpiryDate       date           NULL,
    QtyBase          decimal(19,6)  NOT NULL,
    ReversalOfLotId  bigint         NULL     CONSTRAINT FK_SDNLot_ReversalOf REFERENCES sales.SalesDeliveryNoteLot (Id),
    StockMovementId  bigint         NULL,
    UnitCostRon      decimal(19,6)  NULL,
    CostAmountRon    decimal(19,4)  NULL,
    CONSTRAINT CK_SDNLot_Qty CHECK (QtyBase > 0)
);
CREATE INDEX IX_SDNLot_Line ON sales.SalesDeliveryNoteLot (LineId);
CREATE INDEX IX_SDNLot_Lot ON sales.SalesDeliveryNoteLot (LotId) WHERE LotId IS NOT NULL;
GO
