-- 02.15 M7 Inventarierea, pasul M7.3 (M7 2 regulile 4, 5; 3.3, 3.4): rezolvarea diferentelor si inchiderea. O diferenta e a unei linii (lipsa, plus
-- de cantitate pe o pozitie OB, gasit in alt loc, stare defect/nefolosit, verificare documentara neconfirmata) sau a unei scanari extra (eticheta
-- necunoscuta, bun fara eticheta: randul din fa.AssetCountScan cu AssetCountLineId NULL tine locul tabelului AssetCountExtra din specificatie).
-- Rezolvarea are felul (DifferenceKind), decizia (ResolutionKind), imputarea, valoarea justa si grupa (plus), motivul si documentul generat la
-- validare (DocumentType + DocumentId). Inventarul tine momentele validarii si inchiderii.
--
-- DifferenceKind: 1 lipsa · 2 plus de cantitate (OB) · 3 alt loc · 4 stare · 5 extra · 6 verificare documentara neconfirmata.
-- ResolutionKind: 1 lipsa imputata · 2 lipsa neimputabila · 3 plus · 4 mutare · 5 depreciere · 6 casare · 7 conservare · 8 fara actiune ·
--                 9 eroare de scanare · 10 iesit ulterior · 11 confirmat documentar.

ALTER TABLE fa.AssetCount ADD
    ValidatedAt  datetime2(3)  NULL,
    ValidatedBy  int           NULL,
    ClosedAt     datetime2(3)  NULL,
    ClosedBy     int           NULL;
GO

CREATE TABLE fa.AssetCountResolution (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCountResolution PRIMARY KEY,
    AssetCountId          bigint            NOT NULL CONSTRAINT FK_AssetCountResolution_Count REFERENCES fa.AssetCount(Id),
    AssetCountLineId      bigint            NULL CONSTRAINT FK_AssetCountResolution_Line REFERENCES fa.AssetCountLine(Id),
    AssetCountScanId      bigint            NULL CONSTRAINT FK_AssetCountResolution_Scan REFERENCES fa.AssetCountScan(Id),
    DifferenceKind        tinyint           NOT NULL CONSTRAINT CK_AssetCountResolution_Difference CHECK (DifferenceKind BETWEEN 1 AND 6),
    ResolutionKind        tinyint           NOT NULL CONSTRAINT CK_AssetCountResolution_Kind CHECK (ResolutionKind BETWEEN 1 AND 11),
    ChargeEmployeeId      int               NULL CONSTRAINT FK_AssetCountResolution_Employee REFERENCES core.Employee(Id),
    ChargeAmount          decimal(19,2)     NULL CONSTRAINT CK_AssetCountResolution_Charge CHECK (ChargeAmount IS NULL OR ChargeAmount > 0),
    FairValue             decimal(19,2)     NULL CONSTRAINT CK_AssetCountResolution_FairValue CHECK (FairValue IS NULL OR FairValue > 0),
    AssetGroupId          int               NULL CONSTRAINT FK_AssetCountResolution_Group REFERENCES fa.AssetGroup(Id),
    Reason                nvarchar(500)     NULL,
    DocumentType          varchar(40)       NULL,
    DocumentId            bigint            NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_AssetCountResolution_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL,
    ModifiedAt            datetime2(3)      NULL,
    ModifiedBy            int               NULL,
    CONSTRAINT CK_AssetCountResolution_Source CHECK ((AssetCountLineId IS NOT NULL AND AssetCountScanId IS NULL)
        OR (AssetCountLineId IS NULL AND AssetCountScanId IS NOT NULL)),
    CONSTRAINT CK_AssetCountResolution_Document CHECK ((DocumentType IS NULL AND DocumentId IS NULL) OR (DocumentType IS NOT NULL AND DocumentId IS NOT NULL))
);
CREATE UNIQUE INDEX UX_AssetCountResolution_Line ON fa.AssetCountResolution (AssetCountLineId, DifferenceKind) WHERE AssetCountLineId IS NOT NULL;
CREATE UNIQUE INDEX UX_AssetCountResolution_Scan ON fa.AssetCountResolution (AssetCountScanId) WHERE AssetCountScanId IS NOT NULL;
CREATE INDEX IX_AssetCountResolution_Count ON fa.AssetCountResolution (AssetCountId);
CREATE INDEX IX_AssetCountResolution_Employee ON fa.AssetCountResolution (ChargeEmployeeId) WHERE ChargeEmployeeId IS NOT NULL;
CREATE INDEX IX_AssetCountResolution_Group ON fa.AssetCountResolution (AssetGroupId) WHERE AssetGroupId IS NOT NULL;
CREATE INDEX IX_AssetCountResolution_Document ON fa.AssetCountResolution (DocumentType, DocumentId) WHERE DocumentId IS NOT NULL;
GO

-- Rezolvarile trimise din ecranul diferentelor (cheia: linia + felul diferentei, sau scanarea extra).
CREATE TYPE fa.AssetCountResolutionList AS TABLE (
    AssetCountLineId  bigint          NULL,
    AssetCountScanId  bigint          NULL,
    DifferenceKind    tinyint         NOT NULL,
    ResolutionKind    tinyint         NOT NULL,
    ChargeEmployeeId  int             NULL,
    ChargeAmount      decimal(19,2)   NULL,
    FairValue         decimal(19,2)   NULL,
    AssetGroupId      int             NULL,
    Reason            nvarchar(500)   NULL
);
GO

-- Documentele generate la validare, legate de rezolvari.
CREATE TYPE fa.AssetCountDocumentLinkList AS TABLE (
    ResolutionId  bigint        NOT NULL PRIMARY KEY,
    DocumentType  varchar(40)   NOT NULL,
    DocumentId    bigint        NOT NULL
);
GO
