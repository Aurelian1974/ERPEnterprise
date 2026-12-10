-- 02.15 M4 3.1, pasul M4.1b (decizia din 10.12.2026): analiticele imobilizarilor pe loc (locatie sau sucursala) si pe gestiune.
-- Gestiunile de mijloace fixe ale firmei (fa.AssetCustody), setarile PlacementAccountAnalytics / CustodyAccountAnalytics, gestiunea pe loc si pe
-- linia bonului de miscare (CustodyId, FromCustodyId). Tipul fa.AssetTransferLineList se reface cu CustodyId (procedura care il foloseste se
-- recreeaza din Programmability).

CREATE TABLE fa.AssetCustody (
    Id                     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCustody PRIMARY KEY,
    CompanyId              int               NOT NULL CONSTRAINT FK_AssetCustody_Company REFERENCES core.Company (Id),
    Code                   nvarchar(20)      NOT NULL,
    Name                   nvarchar(100)     NOT NULL,
    IsActive               bit               NOT NULL CONSTRAINT DF_AssetCustody_IsActive DEFAULT (1),
    CreatedAt              datetime2(3)      NOT NULL CONSTRAINT DF_AssetCustody_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy              int               NOT NULL,
    ModifiedAt             datetime2(3)      NULL,
    ModifiedBy             int               NULL,
    RowVersion             rowversion        NOT NULL,
    CodeKey                AS UPPER(Code) PERSISTED
);
CREATE UNIQUE INDEX UX_AssetCustody_Company_CodeKey ON fa.AssetCustody (CompanyId, CodeKey);
GO

-- 0 fara analitic de loc, 1 pe locatie, 2 pe punctul de lucru (sucursala) al locatiei; gestiunea e un segment separat.
ALTER TABLE fa.FixedAssetSettings ADD
    PlacementAccountAnalytics tinyint NOT NULL CONSTRAINT DF_FixedAssetSettings_PlacementAnalytics DEFAULT (0)
        CONSTRAINT CK_FixedAssetSettings_PlacementAnalytics CHECK (PlacementAccountAnalytics IN (0, 1, 2)),
    CustodyAccountAnalytics bit NOT NULL CONSTRAINT DF_FixedAssetSettings_CustodyAnalytics DEFAULT (0);
GO

ALTER TABLE fa.AssetPlacement ADD CustodyId int NULL CONSTRAINT FK_AssetPlacement_Custody REFERENCES fa.AssetCustody (Id);
GO

CREATE INDEX IX_AssetPlacement_Custody ON fa.AssetPlacement (CustodyId, ValidTo) WHERE CustodyId IS NOT NULL;
GO

ALTER TABLE fa.AssetTransferLine ADD
    CustodyId     int NULL CONSTRAINT FK_AssetTransferLine_Custody REFERENCES fa.AssetCustody (Id),
    FromCustodyId int NULL CONSTRAINT FK_AssetTransferLine_FromCustody REFERENCES fa.AssetCustody (Id);
GO

CREATE INDEX IX_AssetTransferLine_Custody ON fa.AssetTransferLine (CustodyId) WHERE CustodyId IS NOT NULL;
CREATE INDEX IX_AssetTransferLine_FromCustody ON fa.AssetTransferLine (FromCustodyId) WHERE FromCustodyId IS NOT NULL;
GO

DROP PROCEDURE IF EXISTS fa.usp_AssetTransfer_Save;
DROP TYPE fa.AssetTransferLineList;
GO

CREATE TYPE fa.AssetTransferLineList AS TABLE (
    LineNumber             smallint  NOT NULL PRIMARY KEY,
    AssetId                bigint    NOT NULL,
    LocationId             int       NULL,
    ResponsibleEmployeeId  int       NULL,
    CostCenterId           int       NULL,
    DepartmentId           int       NULL,
    CustodyId              int       NULL
);
GO
