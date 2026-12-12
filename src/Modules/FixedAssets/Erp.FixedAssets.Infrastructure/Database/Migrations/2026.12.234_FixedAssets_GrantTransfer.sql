-- 02.15 M4 3.4, pasul 5.1 (dupa M7.8): restul de reluat la venituri al donatiei sau plusului de inventar (4753/4754) trece, la compunere sau
-- descompunere, de pe fisa sursa pe fisele rezultate, proportional cu valoarea bruta BOOK mutata. fa.tvf_AssetGrant citeste transferurile numai pentru
-- documentele validate (stornarea le anuleaza fara alta scriere).
CREATE TABLE fa.AssetGrantTransfer (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetGrantTransfer PRIMARY KEY CLUSTERED,
    AssetRestructureId  bigint            NOT NULL CONSTRAINT FK_AssetGrantTransfer_Restructure REFERENCES fa.AssetRestructure(Id),
    FromAssetId         bigint            NOT NULL CONSTRAINT FK_AssetGrantTransfer_From REFERENCES fa.Asset(Id),
    ToAssetId           bigint            NOT NULL CONSTRAINT FK_AssetGrantTransfer_To REFERENCES fa.Asset(Id),
    Operation           varchar(20)       NOT NULL CONSTRAINT CK_AssetGrantTransfer_Operation CHECK (Operation IN ('DONATION', 'COUNT_SURPLUS')),
    Amount              decimal(19,2)     NOT NULL CONSTRAINT CK_AssetGrantTransfer_Amount CHECK (Amount > 0),
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_AssetGrantTransfer_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy           int               NOT NULL
);
GO

CREATE INDEX IX_AssetGrantTransfer_Restructure ON fa.AssetGrantTransfer (AssetRestructureId);
CREATE INDEX IX_AssetGrantTransfer_From ON fa.AssetGrantTransfer (FromAssetId) INCLUDE (Amount, AssetRestructureId);
CREATE INDEX IX_AssetGrantTransfer_To ON fa.AssetGrantTransfer (ToAssetId) INCLUDE (Amount, Operation, AssetRestructureId);
GO
