-- Stocuri, S7.1: soldurile lunare (02.05, S7 3.2, regula 2): punctul de pornire al rapoartelor la o data, pe interval si al fisei de magazie.

-- Lunile construite ale unei firme; o luna devine „de refacut” (IsStale) cand o miscare, o recalculare sau o ajustare cu data in ea sau inainte
-- schimba registrul, si se reface la urmatoarea construire (inchiderea operativa a lunii sau la cerere).
CREATE TABLE inv.StockMonthlyPeriod (
    CompanyId   int           NOT NULL CONSTRAINT FK_StockMonthlyPeriod_Company REFERENCES core.Company (Id),
    PeriodEnd   date          NOT NULL,
    IsStale     bit           NOT NULL CONSTRAINT DF_StockMonthlyPeriod_IsStale DEFAULT (0),
    BuiltAt     datetime2(3)  NOT NULL,
    BuiltBy     int           NOT NULL,
    CONSTRAINT PK_StockMonthlyPeriod PRIMARY KEY (CompanyId, PeriodEnd),
    CONSTRAINT CK_StockMonthlyPeriod_End CHECK (PeriodEnd = EOMONTH(PeriodEnd))
);
GO

-- Soldul la sfarsitul lunii si rulajele ei, pe gestiune, depozit, varianta si lot (fara RowVersion: se rescrie doar de job, abaterea SQL-11 din S7 7).
CREATE TABLE inv.StockMonthlyBalance (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockMonthlyBalance PRIMARY KEY,
    CompanyId     int            NOT NULL CONSTRAINT FK_StockMonthlyBalance_Company REFERENCES core.Company (Id),
    PeriodEnd     date           NOT NULL,
    WarehouseId   int            NOT NULL CONSTRAINT FK_StockMonthlyBalance_Warehouse REFERENCES inv.Warehouse (Id),
    DepotId       int            NULL CONSTRAINT FK_StockMonthlyBalance_Depot REFERENCES inv.Depot (Id),
    ItemVariantId int            NOT NULL CONSTRAINT FK_StockMonthlyBalance_ItemVariant REFERENCES core.ItemVariant (Id),
    LotId         int            NULL,          -- ca in inv.Stock, fara FK (lotul tehnic al articolelor neurmarite)
    DepotKey      AS ISNULL(DepotId, 0) PERSISTED,
    LotKey        AS ISNULL(LotId, 0) PERSISTED,
    OpeningQty    decimal(19,6)  NOT NULL,
    OpeningValue  decimal(19,2)  NOT NULL,
    InQty         decimal(19,6)  NOT NULL,
    InValue       decimal(19,2)  NOT NULL,
    OutQty        decimal(19,6)  NOT NULL,
    OutValue      decimal(19,2)  NOT NULL,
    AdjustValue   decimal(19,2)  NOT NULL,      -- ajustarile de cost care schimba stocul (S3, InStock = 1), cu data contabila in luna
    ClosingQty    decimal(19,6)  NOT NULL,
    ClosingValue  decimal(19,2)  NOT NULL,
    CONSTRAINT FK_StockMonthlyBalance_Period FOREIGN KEY (CompanyId, PeriodEnd) REFERENCES inv.StockMonthlyPeriod (CompanyId, PeriodEnd) ON DELETE CASCADE,
    CONSTRAINT CK_StockMonthlyBalance_Rollup CHECK (ClosingQty = OpeningQty + InQty - OutQty AND ClosingValue = OpeningValue + InValue - OutValue + AdjustValue)
);
CREATE UNIQUE INDEX UX_StockMonthlyBalance_Key ON inv.StockMonthlyBalance (CompanyId, PeriodEnd, WarehouseId, DepotKey, ItemVariantId, LotKey);
CREATE INDEX IX_StockMonthlyBalance_Warehouse ON inv.StockMonthlyBalance (WarehouseId, PeriodEnd) INCLUDE (ItemVariantId, ClosingQty, ClosingValue);
CREATE INDEX IX_StockMonthlyBalance_ItemVariantId ON inv.StockMonthlyBalance (ItemVariantId);
CREATE INDEX IX_StockMonthlyBalance_DepotId ON inv.StockMonthlyBalance (DepotId) WHERE DepotId IS NOT NULL;
GO
