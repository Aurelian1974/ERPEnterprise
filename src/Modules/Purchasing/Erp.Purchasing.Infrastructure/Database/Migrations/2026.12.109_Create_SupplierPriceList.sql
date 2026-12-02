-- Achizitii A1.3 (02.04, A1 3.6): listele de preturi ale furnizorilor. Antetul are moneda si perioada; liniile au pragul (MinQty, in UM liniei) si, optional,
-- o perioada proprie (promotii). SourceQuotationId nu are cheie straina (oferta furnizorului apare cu A2). Starea: 1 Ciorna, 2 Activa, 3 Expirata
-- (inchisa), 4 Inlocuita (inchisa de activarea unei liste noi). Doar ciorna se editeaza; liniile se sterg in cascada doar odata cu ciorna (SQL-15).

CREATE TABLE purch.SupplierPriceList (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierPriceList PRIMARY KEY,
    CompanyId         int               NOT NULL CONSTRAINT FK_SupplierPriceList_Company REFERENCES core.Company (Id),
    PartnerId         int               NOT NULL CONSTRAINT FK_SupplierPriceList_Partner REFERENCES core.Partner (Id),
    Code              nvarchar(30)      NOT NULL,
    CodeKey           AS UPPER(Code) PERSISTED,
    Name              nvarchar(200)     NOT NULL,
    CurrencyCode      char(3)           NOT NULL CONSTRAINT FK_SupplierPriceList_Currency REFERENCES core.Currency (Code),
    PricesIncludeVat  bit               NOT NULL CONSTRAINT DF_SupplierPriceList_PricesIncludeVat DEFAULT (0),
    ValidFrom         date              NOT NULL,
    ValidTo           date              NULL,
    SourceQuotationId int               NULL,
    Status            tinyint           NOT NULL CONSTRAINT DF_SupplierPriceList_Status DEFAULT (1),
    Notes             nvarchar(1000)    NULL,
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_SupplierPriceList_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    ModifiedAt        datetime2(3)      NULL,
    ModifiedBy        int               NULL,
    RowVersion        rowversion        NOT NULL,
    CONSTRAINT UQ_SupplierPriceList_Code UNIQUE (CompanyId, PartnerId, CodeKey),
    CONSTRAINT CK_SupplierPriceList_Status CHECK (Status IN (1, 2, 3, 4)),
    CONSTRAINT CK_SupplierPriceList_Period CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom)
);
GO
CREATE INDEX IX_SupplierPriceList_Partner ON purch.SupplierPriceList (CompanyId, PartnerId, Status, ValidFrom);
GO

CREATE TABLE purch.SupplierPriceListLine (
    Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierPriceListLine PRIMARY KEY,
    PriceListId   int               NOT NULL CONSTRAINT FK_SupplierPriceListLine_List REFERENCES purch.SupplierPriceList (Id) ON DELETE CASCADE,
    ItemVariantId int               NOT NULL CONSTRAINT FK_SupplierPriceListLine_Variant REFERENCES core.ItemVariant (Id),
    UomId         int               NOT NULL CONSTRAINT FK_SupplierPriceListLine_Uom REFERENCES core.UnitOfMeasure (Id),
    MinQty        decimal(19,6)     NOT NULL CONSTRAINT DF_SupplierPriceListLine_MinQty DEFAULT (0),
    UnitPrice     decimal(19,6)     NOT NULL,
    DiscountPct   decimal(9,4)      NOT NULL CONSTRAINT DF_SupplierPriceListLine_DiscountPct DEFAULT (0),
    LineValidFrom date              NULL,
    LineValidTo   date              NULL,
    CONSTRAINT UQ_SupplierPriceListLine_Break UNIQUE (PriceListId, ItemVariantId, UomId, MinQty, LineValidFrom),
    CONSTRAINT CK_SupplierPriceListLine_Values CHECK (MinQty >= 0 AND UnitPrice >= 0 AND DiscountPct BETWEEN 0 AND 100),
    CONSTRAINT CK_SupplierPriceListLine_Period CHECK (LineValidTo IS NULL OR LineValidFrom IS NULL OR LineValidTo >= LineValidFrom)
);
GO
CREATE INDEX IX_SupplierPriceListLine_Variant ON purch.SupplierPriceListLine (ItemVariantId) INCLUDE (PriceListId, UnitPrice, MinQty);
GO
