-- Compunerea pe o fisa existenta (02.15 M4 3.4, raspunsul 10 al expertului contabil, plan 5.1): sursele se adauga la o fisa tinta existenta, din aceeasi
-- grupa, care isi pastreaza numarul; durata ei ramasa ramane sau se prelungeste (RemainingLifeMonths pe linia tintei), pe fiecare regim. Durata
-- dinainte a regimurilor tintei se tine pe document, ca stornarea s-o refaca.
ALTER TABLE fa.AssetRestructure ADD TargetAssetId bigint NULL CONSTRAINT FK_AssetRestructure_TargetAsset REFERENCES fa.Asset (Id);
GO

CREATE INDEX IX_AssetRestructure_TargetAsset ON fa.AssetRestructure (TargetAssetId) WHERE TargetAssetId IS NOT NULL;
GO

CREATE TABLE fa.AssetRestructureTargetBook (
    Id                     bigint       IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetRestructureTargetBook PRIMARY KEY CLUSTERED,
    AssetRestructureId     bigint       NOT NULL CONSTRAINT FK_AssetRestructureTargetBook_Restructure REFERENCES fa.AssetRestructure (Id),
    AssetId                bigint       NOT NULL CONSTRAINT FK_AssetRestructureTargetBook_Asset REFERENCES fa.Asset (Id),
    BookCode               varchar(4)   NOT NULL,
    PriorUsefulLifeMonths  smallint     NOT NULL,
    NewUsefulLifeMonths    smallint     NOT NULL,
    CreatedAt              datetime2(3) NOT NULL CONSTRAINT DF_AssetRestructureTargetBook_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE UNIQUE INDEX UX_AssetRestructureTargetBook_Doc_Book ON fa.AssetRestructureTargetBook (AssetRestructureId, AssetId, BookCode);
CREATE INDEX IX_AssetRestructureTargetBook_Asset ON fa.AssetRestructureTargetBook (AssetId);
GO
