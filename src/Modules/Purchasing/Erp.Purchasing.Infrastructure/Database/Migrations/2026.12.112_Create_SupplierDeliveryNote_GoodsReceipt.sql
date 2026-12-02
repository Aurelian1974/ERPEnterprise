-- Achizitii A4.1 (02.04, A4 3 si 7): avizul furnizorului si NIR-ul (antet, linii, urmarire pe lot / serie). Gestiunea si depozitul nu au cheie straina
-- (schema inv se creeaza dupa purch); le verifica handler-ul prin IWarehouseLookup (53302). Diferentele, comisia si PV-ul (A4.2), liniile de retur (A4.3)
-- si componentele de cost (A6) vin cu partile lor. Numarul avizului si cel al NIR-ului se aloca din core.NumberSeries (seriile AV si NIR).

-- Avizul furnizorului (A4 3.1). Status: 1 Sosit, 2 In receptie (are NIR in ciorna), 3 Receptionat, 9 Anulat. SupplierDocKey = numarul fara spatii si cu majuscule
-- (SQL-21): „IC 5530” si „ic5530” sunt acelasi aviz; unicitatea e pe furnizor si an si nu cuprinde avizele anulate.
CREATE TABLE purch.SupplierDeliveryNote (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierDeliveryNote PRIMARY KEY,
    CompanyId         int               NOT NULL CONSTRAINT FK_SupplierDeliveryNote_Company REFERENCES core.Company (Id),
    Number            nvarchar(30)      NOT NULL,
    TransactionTypeId int               NOT NULL CONSTRAINT FK_SupplierDeliveryNote_TransactionType REFERENCES core.TransactionType (Id),
    PartnerId         int               NOT NULL CONSTRAINT FK_SupplierDeliveryNote_Partner REFERENCES core.Partner (Id),
    DepotId           int               NULL,
    WarehouseId       int               NOT NULL,
    SupplierDocNo     nvarchar(40)      NOT NULL,
    SupplierDocDate   date              NOT NULL,
    SupplierDocKey    AS UPPER(REPLACE(SupplierDocNo, N' ', N'')) PERSISTED,
    SupplierDocYear   AS YEAR(SupplierDocDate) PERSISTED,
    ArrivedAt         datetime2(0)      NOT NULL,
    VehicleNo         nvarchar(20)      NULL,
    DriverName        nvarchar(100)     NULL,
    CarrierPartnerId  int               NULL CONSTRAINT FK_SupplierDeliveryNote_Carrier REFERENCES core.Partner (Id),
    TransportUit      nvarchar(20)      NULL,
    [Status]          tinyint           NOT NULL CONSTRAINT DF_SupplierDeliveryNote_Status DEFAULT (1),
    Notes             nvarchar(500)     NULL,
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_SupplierDeliveryNote_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    ModifiedAt        datetime2(3)      NULL,
    ModifiedBy        int               NULL,
    RowVersion        rowversion        NOT NULL,
    CONSTRAINT CK_SupplierDeliveryNote_Status CHECK ([Status] IN (1, 2, 3, 9))
);
GO
CREATE UNIQUE INDEX UX_SupplierDeliveryNote_Number ON purch.SupplierDeliveryNote (CompanyId, Number);
CREATE UNIQUE INDEX UX_SupplierDeliveryNote_SupplierDoc ON purch.SupplierDeliveryNote (CompanyId, PartnerId, SupplierDocKey, SupplierDocYear) WHERE [Status] <> 9;
CREATE INDEX IX_SupplierDeliveryNote_Status ON purch.SupplierDeliveryNote (CompanyId, [Status]) INCLUDE (PartnerId, ArrivedAt);
GO

-- Linia avizului (A4 3.1): cantitatea de pe aviz, lotul si termenul declarate (propuse pe randul de urmarire al NIR-ului).
CREATE TABLE purch.SupplierDeliveryNoteLine (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierDeliveryNoteLine PRIMARY KEY,
    NoteId             bigint            NOT NULL CONSTRAINT FK_SupplierDeliveryNoteLine_Note REFERENCES purch.SupplierDeliveryNote (Id),
    LineNumber         smallint          NOT NULL,
    ItemVariantId      int               NOT NULL CONSTRAINT FK_SupplierDeliveryNoteLine_Variant REFERENCES core.ItemVariant (Id),
    UomId              int               NOT NULL CONSTRAINT FK_SupplierDeliveryNoteLine_Uom REFERENCES core.UnitOfMeasure (Id),
    Qty                decimal(19,6)     NOT NULL,
    QtyBase            decimal(19,6)     NOT NULL,
    SupplierItemCode   nvarchar(100)     NULL,
    DeclaredLotCode    nvarchar(60)      NULL,
    DeclaredExpiryDate date              NULL,
    UnitPrice          decimal(19,6)     NULL,
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_SupplierDeliveryNoteLine_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int               NOT NULL,
    RowVersion         rowversion        NOT NULL,
    CONSTRAINT UQ_SupplierDeliveryNoteLine_LineNo UNIQUE (NoteId, LineNumber),
    CONSTRAINT CK_SupplierDeliveryNoteLine_Qty CHECK (Qty > 0 AND QtyBase > 0 AND (UnitPrice IS NULL OR UnitPrice >= 0))
);
GO

-- NIR-ul (A4 3.2). Status: 1 Ciorna, 2 In numarare (A4.2), 3 Validat, 4 Stornat (A4.3), 9 Anulat. Numarul se aloca la validare (seria NIR), nu la ciorna.
-- SupplierDocKind: 1 aviz, 2 factura, 3 fara document. Valorile se calculeaza in handler (SP-13): NetAmount in moneda NIR-ului, NetAmountRon si VatAmountRon la
-- cursul zilei receptiei, pe cantitatea acceptata.
CREATE TABLE purch.GoodsReceipt (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_GoodsReceipt PRIMARY KEY,
    CompanyId         int               NOT NULL CONSTRAINT FK_GoodsReceipt_Company REFERENCES core.Company (Id),
    Number            nvarchar(30)      NULL,
    TransactionTypeId int               NOT NULL CONSTRAINT FK_GoodsReceipt_TransactionType REFERENCES core.TransactionType (Id),
    PartnerId         int               NOT NULL CONSTRAINT FK_GoodsReceipt_Partner REFERENCES core.Partner (Id),
    DepotId           int               NULL,
    WarehouseId       int               NOT NULL,
    ReceiptDate       date              NOT NULL,
    AccountingDate    date              NOT NULL,
    CurrencyCode      char(3)           NOT NULL CONSTRAINT FK_GoodsReceipt_Currency REFERENCES core.Currency (Code),
    ExchangeRate      decimal(19,8)     NOT NULL CONSTRAINT DF_GoodsReceipt_ExchangeRate DEFAULT (1),
    ExchangeRateDate  date              NULL,
    SupplierDocKind   tinyint           NOT NULL CONSTRAINT DF_GoodsReceipt_SupplierDocKind DEFAULT (3),
    SupplierDocNo     nvarchar(40)      NULL,
    SupplierDocDate   date              NULL,
    [Status]          tinyint           NOT NULL CONSTRAINT DF_GoodsReceipt_Status DEFAULT (1),
    IsReversal        bit               NOT NULL CONSTRAINT DF_GoodsReceipt_IsReversal DEFAULT (0),
    ReversalOfId      bigint            NULL CONSTRAINT FK_GoodsReceipt_ReversalOf REFERENCES purch.GoodsReceipt (Id),
    ReversedById      bigint            NULL,
    NetAmount         decimal(19,4)     NOT NULL CONSTRAINT DF_GoodsReceipt_NetAmount DEFAULT (0),
    NetAmountRon      decimal(19,4)     NOT NULL CONSTRAINT DF_GoodsReceipt_NetAmountRon DEFAULT (0),
    VatAmountRon      decimal(19,4)     NOT NULL CONSTRAINT DF_GoodsReceipt_VatAmountRon DEFAULT (0),
    ValidatedAt       datetime2(3)      NULL,
    ValidatedBy       int               NULL,
    Notes             nvarchar(500)     NULL,
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_GoodsReceipt_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    ModifiedAt        datetime2(3)      NULL,
    ModifiedBy        int               NULL,
    RowVersion        rowversion        NOT NULL,
    CONSTRAINT CK_GoodsReceipt_Status CHECK ([Status] IN (1, 2, 3, 4, 9)),
    CONSTRAINT CK_GoodsReceipt_Kind CHECK (SupplierDocKind IN (1, 2, 3)),
    CONSTRAINT CK_GoodsReceipt_Numbered CHECK ([Status] IN (1, 2, 9) OR Number IS NOT NULL)
);
GO
CREATE UNIQUE INDEX UX_GoodsReceipt_Number ON purch.GoodsReceipt (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_GoodsReceipt_Status ON purch.GoodsReceipt (CompanyId, [Status], ReceiptDate) INCLUDE (PartnerId, WarehouseId, NetAmountRon);
CREATE INDEX IX_GoodsReceipt_Partner ON purch.GoodsReceipt (PartnerId, ReceiptDate);
GO

-- Linia NIR-ului (A4 3.3). Patru cantitati (A4 2, regula 2): pe document, numarata, acceptata si refuzata, cu Accepted + Refused = Counted; doar cea acceptata intra
-- in stoc, consuma sursa si se factureaza. UnitCostRon = pretul net in lei pe UM de baza (InboundUnitCost). OverToleranceReason: motivul acceptarii unui plus peste
-- toleranta de catre cine are dreptul (53303).
CREATE TABLE purch.GoodsReceiptLine (
    Id                   bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_GoodsReceiptLine PRIMARY KEY,
    ReceiptId            bigint            NOT NULL CONSTRAINT FK_GoodsReceiptLine_Receipt REFERENCES purch.GoodsReceipt (Id),
    LineNumber           smallint          NOT NULL,
    ItemVariantId        int               NOT NULL CONSTRAINT FK_GoodsReceiptLine_Variant REFERENCES core.ItemVariant (Id),
    UomId                int               NOT NULL CONSTRAINT FK_GoodsReceiptLine_Uom REFERENCES core.UnitOfMeasure (Id),
    UomFactor            decimal(19,6)     NOT NULL,
    DocQty               decimal(19,6)     NULL,
    ExpectedQty          decimal(19,6)     NULL,
    CountedQty           decimal(19,6)     NOT NULL CONSTRAINT DF_GoodsReceiptLine_Counted DEFAULT (0),
    AcceptedQty          decimal(19,6)     NOT NULL CONSTRAINT DF_GoodsReceiptLine_Accepted DEFAULT (0),
    RefusedQty           decimal(19,6)     NOT NULL CONSTRAINT DF_GoodsReceiptLine_Refused DEFAULT (0),
    AcceptedQtyBase      AS (CONVERT(decimal(19,6), AcceptedQty * UomFactor)) PERSISTED,
    UnitPrice            decimal(19,6)     NOT NULL,
    DiscountPct          decimal(9,4)      NOT NULL CONSTRAINT DF_GoodsReceiptLine_Discount DEFAULT (0),
    VatRateId            int               NOT NULL CONSTRAINT FK_GoodsReceiptLine_VatRate REFERENCES core.VatRate (Id),
    NetAmount            decimal(19,4)     NOT NULL CONSTRAINT DF_GoodsReceiptLine_NetAmount DEFAULT (0),
    NetAmountRon         decimal(19,4)     NOT NULL CONSTRAINT DF_GoodsReceiptLine_NetAmountRon DEFAULT (0),
    VatAmountRon         decimal(19,4)     NOT NULL CONSTRAINT DF_GoodsReceiptLine_VatAmountRon DEFAULT (0),
    UnitCostRon          decimal(19,6)     NOT NULL CONSTRAINT DF_GoodsReceiptLine_UnitCostRon DEFAULT (0),
    CostCenterId         int               NULL CONSTRAINT FK_GoodsReceiptLine_CostCenter REFERENCES core.DimensionValue (Id),
    ProjectId            int               NULL CONSTRAINT FK_GoodsReceiptLine_Project REFERENCES core.DimensionValue (Id),
    CloseSourceRemainder bit               NOT NULL CONSTRAINT DF_GoodsReceiptLine_Close DEFAULT (0),
    OverToleranceReason  nvarchar(500)     NULL,
    Notes                nvarchar(500)     NULL,
    RowVersion           rowversion        NOT NULL,
    CONSTRAINT UQ_GoodsReceiptLine_LineNo UNIQUE (ReceiptId, LineNumber),
    CONSTRAINT CK_GoodsReceiptLine_Qty CHECK (CountedQty >= 0 AND AcceptedQty >= 0 AND RefusedQty >= 0 AND AcceptedQty + RefusedQty = CountedQty),
    CONSTRAINT CK_GoodsReceiptLine_Price CHECK (UnitPrice >= 0 AND DiscountPct BETWEEN 0 AND 100)
);
GO
CREATE INDEX IX_GoodsReceiptLine_Variant ON purch.GoodsReceiptLine (ItemVariantId) INCLUDE (ReceiptId, AcceptedQtyBase);
GO

-- Sursele unei linii de NIR generate din comanda sau din aviz (A4 4.2 pasul 3): o linie are una (NIR-CF, avizul manual) sau doua (NIR-AV: linia avizului si cea a comenzii
-- din spatele ei). Legaturile RECEIVE din Nucleu se reconstruiesc din acest tabel cand se schimba cantitatea acceptata, inclusiv cand a fost zero (o legatura cere cantitate > 0).
CREATE TABLE purch.GoodsReceiptLineSource (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_GoodsReceiptLineSource PRIMARY KEY,
    LineId             bigint            NOT NULL CONSTRAINT FK_GoodsReceiptLineSource_Line REFERENCES purch.GoodsReceiptLine (Id) ON DELETE CASCADE,
    SourceDocumentType varchar(40)       NOT NULL,
    SourceDocumentId   bigint            NOT NULL,
    SourceLineId       bigint            NOT NULL,
    CONSTRAINT UQ_GoodsReceiptLineSource UNIQUE (LineId, SourceDocumentType, SourceLineId)
);
GO

-- Randul de urmarire (A4 3.3): unitatea trimisa la stoc (StockMovementRequest.SourceLineId = Id). Fiecare linie cu cantitate acceptata are cel putin un rand, chiar si
-- pentru articolele fara lot; suma randurilor = cantitatea acceptata (53304). LotId, SerialId si StockMovementId se completeaza la validare.
CREATE TABLE purch.GoodsReceiptLineTracking (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_GoodsReceiptLineTracking PRIMARY KEY,
    LineId           bigint            NOT NULL CONSTRAINT FK_GoodsReceiptLineTracking_Line REFERENCES purch.GoodsReceiptLine (Id),
    Seq              smallint          NOT NULL,
    Qty              decimal(19,6)     NOT NULL,
    QtyBase          decimal(19,6)     NOT NULL,
    LotCode          nvarchar(60)      NULL,
    ProductionDate   date              NULL,
    ExpiryDate       date              NULL,
    SerialNo         nvarchar(100)     NULL,
    Gs1Raw           nvarchar(200)     NULL,
    LotId            int               NULL,
    SerialId         int               NULL,
    StockMovementId  bigint            NULL,
    RowVersion       rowversion        NOT NULL,
    CONSTRAINT UQ_GoodsReceiptLineTracking_Seq UNIQUE (LineId, Seq),
    CONSTRAINT CK_GoodsReceiptLineTracking_Qty CHECK (Qty > 0 AND QtyBase > 0)
);
GO
CREATE UNIQUE INDEX UX_GoodsReceiptLineTracking_Serial ON purch.GoodsReceiptLineTracking (LineId, SerialNo) WHERE SerialNo IS NOT NULL;
CREATE INDEX IX_GoodsReceiptLineTracking_Lot ON purch.GoodsReceiptLineTracking (LotId) WHERE LotId IS NOT NULL;
GO

-- Permisiunea pe linie a motivului acceptarii peste toleranta se verifica in handler; jurnalul de exceptii (A7) preia motivul cand exista.
