-- Achizitii A4.3 (02.04, A4 3.5, 4.11, 7): returul la furnizor. Din NIR (RT-NIR) fiecare linie e un rand de urmarire al liniei NIR-ului (lotul sau seria lui, 53318),
-- cu pretul si costul copiate din NIR; iese din stoc la acest cost (cost impus, Stocuri S3 3.2). Manual (RT-MAN) liniile au pretul introdus si costul metodei.
-- Motivul: ReasonId trimite la nomenclatorul Nucleului (fara cheie straina, ca la diferentele de receptie), iar Reason e textul liber; cel putin unul (53320).
-- Gestiunea nu are cheie straina (schema inv e a Stocurilor); handlerul o verifica prin IWarehouseLookup.

CREATE TABLE purch.SupplierReturn (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierReturn PRIMARY KEY,
    CompanyId         int               NOT NULL CONSTRAINT FK_SupplierReturn_Company REFERENCES core.Company (Id),
    Number            nvarchar(30)      NULL,
    TransactionTypeId int               NOT NULL CONSTRAINT FK_SupplierReturn_TransactionType REFERENCES core.TransactionType (Id),
    PartnerId         int               NOT NULL CONSTRAINT FK_SupplierReturn_Partner REFERENCES core.Partner (Id),
    DepotId           int               NULL,
    WarehouseId       int               NOT NULL,
    ReturnDate        date              NOT NULL,
    CurrencyCode      char(3)           NOT NULL CONSTRAINT FK_SupplierReturn_Currency REFERENCES core.Currency (Code),
    ExchangeRate      decimal(19,8)     NOT NULL CONSTRAINT DF_SupplierReturn_ExchangeRate DEFAULT (1),
    ReasonId          int               NULL,
    Reason            nvarchar(500)     NULL,
    ExpectCreditNote  bit               NOT NULL CONSTRAINT DF_SupplierReturn_ExpectCreditNote DEFAULT (1),
    TransportUit      nvarchar(40)      NULL,
    VehicleNo         nvarchar(20)      NULL,
    DriverName        nvarchar(100)     NULL,
    [Status]          tinyint           NOT NULL CONSTRAINT DF_SupplierReturn_Status DEFAULT (1),
    NetAmount         decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierReturn_NetAmount DEFAULT (0),
    NetAmountRon      decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierReturn_NetAmountRon DEFAULT (0),
    VatAmountRon      decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierReturn_VatAmountRon DEFAULT (0),
    CostAmountRon     decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierReturn_CostAmountRon DEFAULT (0),
    ValidatedAt       datetime2(3)      NULL,
    ValidatedBy       int               NULL,
    Notes             nvarchar(500)     NULL,
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_SupplierReturn_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    ModifiedAt        datetime2(3)      NULL,
    ModifiedBy        int               NULL,
    RowVersion        rowversion        NOT NULL,
    CONSTRAINT CK_SupplierReturn_Status CHECK ([Status] IN (1, 3, 4, 9)),
    CONSTRAINT CK_SupplierReturn_Numbered CHECK ([Status] IN (1, 9) OR Number IS NOT NULL),
    CONSTRAINT CK_SupplierReturn_Rate CHECK (ExchangeRate > 0)
);
GO
CREATE UNIQUE INDEX UX_SupplierReturn_Number ON purch.SupplierReturn (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_SupplierReturn_Status ON purch.SupplierReturn (CompanyId, [Status], ReturnDate) INCLUDE (PartnerId, WarehouseId, NetAmountRon);
GO

CREATE TABLE purch.SupplierReturnLine (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierReturnLine PRIMARY KEY,
    ReturnId            bigint            NOT NULL CONSTRAINT FK_SupplierReturnLine_Return REFERENCES purch.SupplierReturn (Id),
    LineNumber          smallint          NOT NULL,
    ItemVariantId       int               NOT NULL CONSTRAINT FK_SupplierReturnLine_Variant REFERENCES core.ItemVariant (Id),
    UomId               int               NOT NULL CONSTRAINT FK_SupplierReturnLine_Uom REFERENCES core.UnitOfMeasure (Id),
    UomFactor           decimal(19,6)     NOT NULL,
    Qty                 decimal(19,6)     NOT NULL,
    QtyBase             decimal(19,6)     NOT NULL,
    LotId               int               NULL,
    LotCode             nvarchar(60)      NULL,
    SerialId            int               NULL,
    SerialNo            nvarchar(100)     NULL,
    SourceReceiptLineId bigint            NULL CONSTRAINT FK_SupplierReturnLine_ReceiptLine REFERENCES purch.GoodsReceiptLine (Id),
    SourceTrackingId    bigint            NULL CONSTRAINT FK_SupplierReturnLine_Tracking REFERENCES purch.GoodsReceiptLineTracking (Id),
    UnitPrice           decimal(19,6)     NOT NULL,
    DiscountPct         decimal(9,4)      NOT NULL CONSTRAINT DF_SupplierReturnLine_Discount DEFAULT (0),
    VatRateId           int               NOT NULL CONSTRAINT FK_SupplierReturnLine_VatRate REFERENCES core.VatRate (Id),
    NetAmount           decimal(19,4)     NOT NULL,
    NetAmountRon        decimal(19,4)     NOT NULL,
    VatAmountRon        decimal(19,4)     NOT NULL,
    UnitCostRon         decimal(19,6)     NULL,
    CostAmountRon       decimal(19,4)     NULL,
    CostCenterId        int               NULL CONSTRAINT FK_SupplierReturnLine_CostCenter REFERENCES core.DimensionValue (Id),
    ProjectId           int               NULL CONSTRAINT FK_SupplierReturnLine_Project REFERENCES core.DimensionValue (Id),
    StockMovementId     bigint            NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT UQ_SupplierReturnLine_LineNo UNIQUE (ReturnId, LineNumber),
    CONSTRAINT CK_SupplierReturnLine_Qty CHECK (Qty > 0 AND QtyBase > 0 AND UomFactor > 0),
    CONSTRAINT CK_SupplierReturnLine_Price CHECK (UnitPrice >= 0 AND DiscountPct BETWEEN 0 AND 100),
    CONSTRAINT CK_SupplierReturnLine_Source CHECK (SourceTrackingId IS NULL OR SourceReceiptLineId IS NOT NULL)
);
GO
CREATE INDEX IX_SupplierReturnLine_ReceiptLine ON purch.SupplierReturnLine (SourceReceiptLineId) INCLUDE (ReturnId, QtyBase) WHERE SourceReceiptLineId IS NOT NULL;
CREATE INDEX IX_SupplierReturnLine_Tracking ON purch.SupplierReturnLine (SourceTrackingId) INCLUDE (ReturnId, QtyBase) WHERE SourceTrackingId IS NOT NULL;
GO
