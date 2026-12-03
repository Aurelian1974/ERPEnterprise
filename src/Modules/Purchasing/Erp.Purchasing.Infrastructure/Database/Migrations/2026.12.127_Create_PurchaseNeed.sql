-- Achizitii A2.2 (02.04, A2 3.3, 4.2, 4.3): necesarul de aprovizionare (seria NC) cu liniile pe origini (referat, stoc sub minim, MRP, manual), instantaneul
-- calculului, furnizorul, pretul, achizitorul si actiunea; sursele liniilor din referate (legaturile NEED se tin si in Nucleu); randurile MRP primite.

-- Status: 1 Ciorna, 3 Validat, 4 Inchis, 9 Anulat.
CREATE TABLE purch.PurchaseNeed (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseNeed PRIMARY KEY,
    CompanyId         int               NOT NULL CONSTRAINT FK_PurchaseNeed_Company REFERENCES core.Company (Id),
    Number            nvarchar(30)      NULL,
    DocDate           date              NOT NULL,
    TransactionTypeId int               NOT NULL CONSTRAINT FK_PurchaseNeed_Transaction REFERENCES core.TransactionType (Id),
    HorizonDate       date              NOT NULL,
    ParamsJson        nvarchar(max)     NULL CONSTRAINT CK_PurchaseNeed_Params CHECK (ParamsJson IS NULL OR ISJSON(ParamsJson) = 1),
    CalculatedAt      datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseNeed_CalculatedAt DEFAULT (sysutcdatetime()),
    CalculatedBy      int               NOT NULL,
    [Status]          tinyint           NOT NULL CONSTRAINT DF_PurchaseNeed_Status DEFAULT (1),
    ValidatedAt       datetime2(3)      NULL,
    ValidatedBy       int               NULL,
    RowVersion        rowversion        NOT NULL,
    CONSTRAINT CK_PurchaseNeed_Status CHECK ([Status] IN (1, 3, 4, 9))
);
CREATE UNIQUE INDEX UX_PurchaseNeed_Number ON purch.PurchaseNeed (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_PurchaseNeed_Status ON purch.PurchaseNeed (CompanyId, [Status]);
GO

-- Origin: 1 referat, 2 stoc sub minim, 3 MRP, 4 manual. Action: 1 comanda, 2 cerere de oferta, 3 amanata. IsOpen: linia inca necomandata a unui necesar in ciorna
-- sau validat (o citeste calculul urmator, regula 5, si IPurchaseNeedReader).
CREATE TABLE purch.PurchaseNeedLine (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseNeedLine PRIMARY KEY,
    NeedId                bigint            NOT NULL CONSTRAINT FK_PurchaseNeedLine_Need REFERENCES purch.PurchaseNeed (Id),
    LineNumber            smallint          NOT NULL,
    ItemVariantId         int               NULL CONSTRAINT FK_PurchaseNeedLine_Variant REFERENCES core.ItemVariant (Id),
    Description           nvarchar(300)     NULL,
    WarehouseId           int               NULL,
    NeededBy              date              NOT NULL,
    Origin                tinyint           NOT NULL,
    QtyBase               decimal(19,6)     NOT NULL,
    PurchaseUomId         int               NULL CONSTRAINT FK_PurchaseNeedLine_Uom REFERENCES core.UnitOfMeasure (Id),
    UomFactor             decimal(19,6)     NOT NULL CONSTRAINT DF_PurchaseNeedLine_Factor DEFAULT (1),
    ProjectedMinQty       decimal(19,6)     NULL,
    ProjectedAtHorizonQty decimal(19,6)     NULL,
    MinQty                decimal(19,6)     NULL,
    MaxQty                decimal(19,6)     NULL,
    ReorderQty            decimal(19,6)     NULL,
    OnOrderQty            decimal(19,6)     NULL,
    PartnerId             int               NULL CONSTRAINT FK_PurchaseNeedLine_Partner REFERENCES core.Partner (Id),
    UnitPrice             decimal(19,6)     NULL,
    CurrencyCode          char(3)           NULL,
    DiscountPct           decimal(9,4)      NOT NULL CONSTRAINT DF_PurchaseNeedLine_Discount DEFAULT (0),
    PriceSource           tinyint           NULL,
    BuyerUserId           int               NULL CONSTRAINT FK_PurchaseNeedLine_Buyer REFERENCES core.[User] (Id),
    [Action]              tinyint           NOT NULL,
    MrpDemandId           bigint            NULL,
    IsModified            bit               NOT NULL CONSTRAINT DF_PurchaseNeedLine_Modified DEFAULT (0),
    IsOpen                bit               NOT NULL CONSTRAINT DF_PurchaseNeedLine_Open DEFAULT (1),
    Notes                 nvarchar(500)     NULL,
    CONSTRAINT UQ_PurchaseNeedLine_LineNumber UNIQUE (NeedId, LineNumber),
    CONSTRAINT CK_PurchaseNeedLine_Origin CHECK (Origin BETWEEN 1 AND 4),
    CONSTRAINT CK_PurchaseNeedLine_Action CHECK ([Action] BETWEEN 1 AND 3),
    CONSTRAINT CK_PurchaseNeedLine_Identity CHECK (ItemVariantId IS NOT NULL OR Description IS NOT NULL),
    CONSTRAINT CK_PurchaseNeedLine_Qty CHECK (QtyBase >= 0 AND UomFactor > 0)
);
CREATE INDEX IX_PurchaseNeedLine_Open ON purch.PurchaseNeedLine (ItemVariantId, WarehouseId) INCLUDE (QtyBase, NeededBy) WHERE IsOpen = 1;
CREATE INDEX IX_PurchaseNeedLine_Buyer ON purch.PurchaseNeedLine (BuyerUserId, IsOpen);
GO

-- Liniile de referat din spatele unei linii de necesar (originea 1), cu cantitatea in UM de baza: din ele se refac legaturile NEED la validare.
CREATE TABLE purch.PurchaseNeedLineSource (
    NeedLineId     bigint        NOT NULL CONSTRAINT FK_PurchaseNeedLineSource_Line REFERENCES purch.PurchaseNeedLine (Id) ON DELETE CASCADE,
    RequestId      bigint        NOT NULL,
    RequestLineId  bigint        NOT NULL CONSTRAINT FK_PurchaseNeedLineSource_RequestLine REFERENCES purch.PurchaseRequestLine (Id),
    QtyBase        decimal(19,6) NOT NULL,
    CONSTRAINT PK_PurchaseNeedLineSource PRIMARY KEY (NeedLineId, RequestLineId)
);
GO

-- Randurile de cumparat ale unei rulari MRP (evenimentul NecesarCalculat, 02.08). State: 1 activa, 2 inlocuita, 3 preluata.
CREATE TABLE purch.MrpDemand (
    Id              bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_MrpDemand PRIMARY KEY,
    CompanyId       int               NOT NULL CONSTRAINT FK_MrpDemand_Company REFERENCES core.Company (Id),
    MrpRunId        uniqueidentifier  NOT NULL,
    RunAt           datetime2(3)      NOT NULL,
    ItemVariantId   int               NOT NULL CONSTRAINT FK_MrpDemand_Variant REFERENCES core.ItemVariant (Id),
    WarehouseId     int               NOT NULL,
    QtyBase         decimal(19,6)     NOT NULL,
    NeededBy        date              NOT NULL,
    PlannedOrderRef nvarchar(50)      NOT NULL CONSTRAINT DF_MrpDemand_Ref DEFAULT (N''),
    [State]         tinyint           NOT NULL CONSTRAINT DF_MrpDemand_State DEFAULT (1),
    CONSTRAINT UQ_MrpDemand UNIQUE (MrpRunId, ItemVariantId, WarehouseId, NeededBy, PlannedOrderRef),
    CONSTRAINT CK_MrpDemand_State CHECK ([State] IN (1, 2, 3))
);
CREATE INDEX IX_MrpDemand_State ON purch.MrpDemand (CompanyId, [State], ItemVariantId);
GO
