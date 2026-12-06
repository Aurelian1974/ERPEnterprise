-- Familiile de articole (02.01, 3.3.1; A3, partea de comert exterior) si datele de comert exterior ale articolului.
-- ItemFamily.CnCode e codul NC8 implicit al familiei (Achizitii A6 3.6): articolele cu CnCodeOverridden = 0 il urmeaza, cele cu cod propriu (= 1) nu.
-- CnCode nu are FK spre core.CnCode (codul e unic doar printre codurile NC8, intr-un index filtrat); validitatea se verifica in procedura.
CREATE TABLE core.ItemFamily (
    Id         int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemFamily PRIMARY KEY,
    Code       nvarchar(30)      NOT NULL,
    Name       nvarchar(120)     NOT NULL,
    CnCode     varchar(8)        NULL,
    IsActive   bit               NOT NULL CONSTRAINT DF_ItemFamily_IsActive DEFAULT (1),
    CreatedAt  datetime2(3)      NOT NULL CONSTRAINT DF_ItemFamily_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy  int               NOT NULL,
    ModifiedAt datetime2(3)      NULL,
    ModifiedBy int               NULL,
    RowVersion rowversion        NOT NULL,
    CodeKey    AS UPPER(Code) PERSISTED,
    CONSTRAINT CK_ItemFamily_CnCode CHECK (CnCode IS NULL OR (LEN(CnCode) = 8 AND CnCode NOT LIKE '%[^0-9]%'))
);
CREATE UNIQUE INDEX UX_ItemFamily_CodeKey ON core.ItemFamily (CodeKey);
GO

ALTER TABLE core.Item ADD ItemFamilyId int NULL CONSTRAINT FK_Item_ItemFamily REFERENCES core.ItemFamily (Id);
ALTER TABLE core.Item ADD CnCodeOverridden bit NOT NULL CONSTRAINT DF_Item_CnCodeOverridden DEFAULT (0);
GO
CREATE INDEX IX_Item_ItemFamilyId ON core.Item (ItemFamilyId) WHERE ItemFamilyId IS NOT NULL;
GO

-- Datele de comert exterior ale articolului (A6 3.6, Stocuri S7): tara de origine propusa pe facturile de import, DVI si Intrastat. Masa (NetWeightKg) ramane pe articol.
CREATE TABLE core.ItemTradeInfo (
    ItemId              int           NOT NULL CONSTRAINT PK_ItemTradeInfo PRIMARY KEY CONSTRAINT FK_ItemTradeInfo_Item REFERENCES core.Item (Id),
    CountryOfOriginCode char(2)       NULL CONSTRAINT FK_ItemTradeInfo_Country REFERENCES core.Country (Code),
    ModifiedAt          datetime2(3)  NOT NULL CONSTRAINT DF_ItemTradeInfo_ModifiedAt DEFAULT (sysutcdatetime()),
    ModifiedBy          int           NOT NULL,
    RowVersion          rowversion    NOT NULL
);
GO
