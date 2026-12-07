-- 02.02 Contabilitate, C2 3.2 si 3.3 (machetele c2-03, c2-05): versiunile variantelor si conturile pe grupe de articole si pe gestiuni.
-- PreviousVariantId leaga versiunea noua a unei variante de cea inlocuita: varianta folosita de note nu se modifica pe loc, ci primeste o
-- versiune cu data de la care se aplica, iar cea veche se inchide in ziua dinainte (notele raman legate de versiunea care le-a produs).
-- fin.ItemGroupAccount: contul unei chei (Revenue, Expense, Stock, CostOfSales) pe grupa de articole a firmei; se cauta in sus pe arborele grupelor.
-- fin.WarehouseAccount: contul de stoc al unei gestiuni (dimensiunea WAREHOUSE) a firmei; IsOverride = 1 castiga inaintea articolului si grupei
-- (357, 354, 8033), altfel vine dupa grupa (371 / 378).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

ALTER TABLE fin.PostingModelVariant ADD PreviousVariantId int NULL
    CONSTRAINT FK_PostingModelVariant_Previous REFERENCES fin.PostingModelVariant (Id);
GO

CREATE INDEX IX_PostingModelVariant_PreviousVariantId ON fin.PostingModelVariant (PreviousVariantId) WHERE PreviousVariantId IS NOT NULL;
CREATE INDEX IX_JournalEntry_PostingModelVariantId ON fin.JournalEntry (PostingModelVariantId) WHERE PostingModelVariantId IS NOT NULL;

CREATE TABLE fin.ItemGroupAccount (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemGroupAccount PRIMARY KEY,
    CompanyId    int               NOT NULL CONSTRAINT FK_ItemGroupAccount_Company REFERENCES core.Company (Id),
    ItemGroupId  int               NOT NULL CONSTRAINT FK_ItemGroupAccount_ItemGroup REFERENCES core.ItemGroup (Id),
    AccountKey   varchar(40)       NOT NULL CONSTRAINT FK_ItemGroupAccount_AccountKey REFERENCES fin.AccountKey (Code),
    AccountId    int               NOT NULL CONSTRAINT FK_ItemGroupAccount_Account REFERENCES fin.GlAccount (Id),
    CreatedAt    datetime2(3)      NOT NULL CONSTRAINT DF_ItemGroupAccount_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy    int               NOT NULL,
    ModifiedAt   datetime2(3)      NULL,
    ModifiedBy   int               NULL,
    RowVersion   rowversion        NOT NULL,
    CONSTRAINT UQ_ItemGroupAccount_Company_Group_Key UNIQUE (CompanyId, ItemGroupId, AccountKey),
    CONSTRAINT CK_ItemGroupAccount_AccountKey CHECK (AccountKey IN ('Revenue', 'Expense', 'Stock', 'CostOfSales'))
);
CREATE INDEX IX_ItemGroupAccount_ItemGroupId ON fin.ItemGroupAccount (ItemGroupId);
CREATE INDEX IX_ItemGroupAccount_AccountKey ON fin.ItemGroupAccount (AccountKey);
CREATE INDEX IX_ItemGroupAccount_AccountId ON fin.ItemGroupAccount (AccountId);

CREATE TABLE fin.WarehouseAccount (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_WarehouseAccount PRIMARY KEY,
    CompanyId    int               NOT NULL CONSTRAINT FK_WarehouseAccount_Company REFERENCES core.Company (Id),
    WarehouseId  int               NOT NULL CONSTRAINT FK_WarehouseAccount_Warehouse REFERENCES core.DimensionValue (Id),
    AccountId    int               NOT NULL CONSTRAINT FK_WarehouseAccount_Account REFERENCES fin.GlAccount (Id),
    IsOverride   bit               NOT NULL CONSTRAINT DF_WarehouseAccount_IsOverride DEFAULT (0),
    CreatedAt    datetime2(3)      NOT NULL CONSTRAINT DF_WarehouseAccount_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy    int               NOT NULL,
    ModifiedAt   datetime2(3)      NULL,
    ModifiedBy   int               NULL,
    RowVersion   rowversion        NOT NULL,
    CONSTRAINT UQ_WarehouseAccount_Company_Warehouse UNIQUE (CompanyId, WarehouseId)
);
CREATE INDEX IX_WarehouseAccount_WarehouseId ON fin.WarehouseAccount (WarehouseId);
CREATE INDEX IX_WarehouseAccount_AccountId ON fin.WarehouseAccount (AccountId);
