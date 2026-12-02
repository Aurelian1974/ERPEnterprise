-- Achizitii A1.1 (02.04, A1 3.7, 3.8 si 7): setarile de achizitii ale firmei si achizitorii responsabili. Restul tabelelor A1 (conditiile
-- furnizorului, catalogul, preturile) vin la A1.2–A1.3. DefaultReceiptWarehouseId si OrderPdfTemplateId nu au cheie straina: gestiunile sunt ale
-- Stocurilor (schema inv se creeaza dupa purch), iar sabloanele de tiparire vin cu A3; receptia (A4) verifica gestiunea.

CREATE TABLE purch.PurchaseSettings (
    Id                            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseSettings PRIMARY KEY,
    CompanyId                     int               NOT NULL CONSTRAINT FK_PurchaseSettings_Company REFERENCES core.Company (Id),
    AllowInvoiceWithReceipt       bit               NOT NULL CONSTRAINT DF_PurchaseSettings_AllowInvoiceWithReceipt DEFAULT (1),
    ReceiptTolerancePct           decimal(9,4)      NOT NULL CONSTRAINT DF_PurchaseSettings_ReceiptTolerancePct DEFAULT (0),
    UnderDeliveryAutoClosePct     decimal(9,4)      NOT NULL CONSTRAINT DF_PurchaseSettings_UnderDeliveryAutoClosePct DEFAULT (0),
    RequiresOrder                 tinyint           NOT NULL CONSTRAINT DF_PurchaseSettings_RequiresOrder DEFAULT (1),
    RequiresOrderAboveAmount      decimal(19,4)     NULL,
    BlindReceipt                  bit               NOT NULL CONSTRAINT DF_PurchaseSettings_BlindReceipt DEFAULT (0),
    ReceiptDateRule               tinyint           NOT NULL CONSTRAINT DF_PurchaseSettings_ReceiptDateRule DEFAULT (1),
    PriceVarianceTolerancePct     decimal(9,4)      NOT NULL CONSTRAINT DF_PurchaseSettings_PriceVarianceTolerancePct DEFAULT (0.5),
    PriceVarianceToleranceAmount  decimal(19,4)     NOT NULL CONSTRAINT DF_PurchaseSettings_PriceVarianceToleranceAmount DEFAULT (10),
    QtyVarianceTolerancePct       decimal(9,4)      NOT NULL CONSTRAINT DF_PurchaseSettings_QtyVarianceTolerancePct DEFAULT (0),
    EInvoiceAutoMatch             bit               NOT NULL CONSTRAINT DF_PurchaseSettings_EInvoiceAutoMatch DEFAULT (1),
    EInvoiceAutoLearn             bit               NOT NULL CONSTRAINT DF_PurchaseSettings_EInvoiceAutoLearn DEFAULT (1),
    EInvoiceAutoDraft             bit               NOT NULL CONSTRAINT DF_PurchaseSettings_EInvoiceAutoDraft DEFAULT (0),
    DefaultReceiptWarehouseId     int               NULL,
    OrderPdfTemplateId            int               NULL,
    CreatedAt                     datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseSettings_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy                     int               NOT NULL,
    ModifiedAt                    datetime2(3)      NULL,
    ModifiedBy                    int               NULL,
    RowVersion                    rowversion        NOT NULL,
    CONSTRAINT UQ_PurchaseSettings_Company UNIQUE (CompanyId),
    CONSTRAINT CK_PurchaseSettings_Pct CHECK (ReceiptTolerancePct BETWEEN 0 AND 100 AND UnderDeliveryAutoClosePct BETWEEN 0 AND 100
        AND PriceVarianceTolerancePct BETWEEN 0 AND 100 AND QtyVarianceTolerancePct BETWEEN 0 AND 100),
    CONSTRAINT CK_PurchaseSettings_Amounts CHECK (PriceVarianceToleranceAmount >= 0 AND (RequiresOrderAboveAmount IS NULL OR RequiresOrderAboveAmount >= 0)),
    CONSTRAINT CK_PurchaseSettings_RequiresOrder CHECK (RequiresOrder IN (0, 1, 2)),
    CONSTRAINT CK_PurchaseSettings_ReceiptDateRule CHECK (ReceiptDateRule IN (1, 2))
);
GO

-- Achizitorul responsabil pe furnizor sau pe grupa de articole (si subgrupele ei), cu inlocuitor pe perioade (A1 3.8).
CREATE TABLE purch.BuyerAssignment (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_BuyerAssignment PRIMARY KEY,
    CompanyId        int               NOT NULL CONSTRAINT FK_BuyerAssignment_Company REFERENCES core.Company (Id),
    UserId           int               NOT NULL CONSTRAINT FK_BuyerAssignment_User REFERENCES core.[User] (Id),
    PartnerId        int               NULL CONSTRAINT FK_BuyerAssignment_Partner REFERENCES core.Partner (Id),
    ItemGroupId      int               NULL CONSTRAINT FK_BuyerAssignment_ItemGroup REFERENCES core.ItemGroup (Id),
    IsPrimary        bit               NOT NULL CONSTRAINT DF_BuyerAssignment_IsPrimary DEFAULT (0),
    SubstituteUserId int               NULL CONSTRAINT FK_BuyerAssignment_SubstituteUser REFERENCES core.[User] (Id),
    ValidFrom        date              NULL,
    ValidTo          date              NULL,
    CreatedAt        datetime2(3)      NOT NULL CONSTRAINT DF_BuyerAssignment_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy        int               NOT NULL,
    ModifiedAt       datetime2(3)      NULL,
    ModifiedBy       int               NULL,
    RowVersion       rowversion        NOT NULL,
    CONSTRAINT CK_BuyerAssignment_Target CHECK ((PartnerId IS NULL AND ItemGroupId IS NOT NULL) OR (PartnerId IS NOT NULL AND ItemGroupId IS NULL)),
    CONSTRAINT CK_BuyerAssignment_Period CHECK (ValidFrom IS NULL OR ValidTo IS NULL OR ValidTo >= ValidFrom)
);
CREATE UNIQUE INDEX UX_BuyerAssignment_PrimaryPartner ON purch.BuyerAssignment (CompanyId, PartnerId) WHERE IsPrimary = 1 AND PartnerId IS NOT NULL;
CREATE UNIQUE INDEX UX_BuyerAssignment_PrimaryItemGroup ON purch.BuyerAssignment (CompanyId, ItemGroupId) WHERE IsPrimary = 1 AND ItemGroupId IS NOT NULL;
CREATE INDEX IX_BuyerAssignment_User ON purch.BuyerAssignment (UserId);
GO
