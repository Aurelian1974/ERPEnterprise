-- Stocuri S5.4 (02.05, S5 3.4, 5.1): fluxurile externe ale disponibilului proiectat (TVP), gestiunile care publica disponibilul catre
-- e-commerce, portalul B2B si POS, si ultimul disponibil publicat pe gestiune si SKU (DisponibilModificat se trimite doar la schimbare).
-- Abatere declarata de la SQL-11 pentru PublishedAvailability (fara RowVersion): instantaneu tehnic, scris doar de jobul de publicare.

CREATE TYPE inv.tt_ProjectedFlow AS TABLE (
    RowNo     int            NOT NULL PRIMARY KEY,
    FlowDate  date           NOT NULL,
    Incoming  decimal(19,6)  NOT NULL,
    Outgoing  decimal(19,6)  NOT NULL,
    Kind      tinyint        NOT NULL,      -- 4 comanda la furnizor, 5 comanda de vanzare, 6 ordin de productie, 7 alta sursa
    Reference nvarchar(100)  NULL,
    IsFlagged bit            NOT NULL      -- de exemplu comanda cu limita de credit depasita (CreditHold)
);
GO

ALTER TABLE inv.Warehouse ADD PublishesAvailability bit NOT NULL CONSTRAINT DF_Warehouse_PublishesAvailability DEFAULT (0);
GO

CREATE TABLE inv.PublishedAvailability (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PublishedAvailability PRIMARY KEY,
    WarehouseId   int            NOT NULL CONSTRAINT FK_PublishedAvailability_Warehouse REFERENCES inv.Warehouse (Id),
    ItemVariantId int            NOT NULL CONSTRAINT FK_PublishedAvailability_ItemVariant REFERENCES core.ItemVariant (Id),
    Available     decimal(19,6)  NOT NULL,
    PublishedAt   datetime2(3)   NOT NULL
);
CREATE UNIQUE INDEX UX_PublishedAvailability_Key ON inv.PublishedAvailability (WarehouseId, ItemVariantId) INCLUDE (Available);
CREATE INDEX IX_PublishedAvailability_ItemVariantId ON inv.PublishedAvailability (ItemVariantId);
GO
