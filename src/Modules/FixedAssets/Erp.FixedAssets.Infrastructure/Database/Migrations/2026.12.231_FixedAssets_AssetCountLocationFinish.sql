-- 02.15 M7 Inventarierea, pasul M7.7a (M7 3.2, 4.3; macheta m7-02): „Incheie locatia” pe telefon si eticheta deteriorata.
-- fa.AssetCountLocationFinish: locatia incheiata de comisie la un inventar (momentul, utilizatorul, comisia); informativ (scanarile se primesc in
-- continuare, iar o scanare noua in locatie o redeschide). Eticheta deteriorata: scanarea poate cere reinnoirea etichetei (fa.AssetCountScan.LabelRenewal),
-- iar linia o tine in fa.AssetCountLine.LabelRenewal (coada etichetelor de reinnoit). Tipul fa.AssetCountScanList primeste coloana LabelRenewal;
-- procedura care il foloseste se recreeaza din Programmability.

CREATE TABLE fa.AssetCountLocationFinish (
    AssetCountId  bigint        NOT NULL CONSTRAINT FK_AssetCountLocationFinish_Count REFERENCES fa.AssetCount(Id),
    LocationId    int           NOT NULL CONSTRAINT FK_AssetCountLocationFinish_Location REFERENCES core.Location(Id),
    CommitteeId   int           NOT NULL CONSTRAINT FK_AssetCountLocationFinish_Committee REFERENCES fa.AssetCountCommittee(Id),
    FinishedAt    datetime2(3)  NOT NULL CONSTRAINT DF_AssetCountLocationFinish_FinishedAt DEFAULT (SYSUTCDATETIME()),
    FinishedBy    int           NOT NULL CONSTRAINT FK_AssetCountLocationFinish_User REFERENCES core.[User](Id),
    CONSTRAINT PK_AssetCountLocationFinish PRIMARY KEY (AssetCountId, LocationId)
);
CREATE INDEX IX_AssetCountLocationFinish_Location ON fa.AssetCountLocationFinish (LocationId);
CREATE INDEX IX_AssetCountLocationFinish_Committee ON fa.AssetCountLocationFinish (CommitteeId);
CREATE INDEX IX_AssetCountLocationFinish_User ON fa.AssetCountLocationFinish (FinishedBy);
GO

ALTER TABLE fa.AssetCountScan ADD LabelRenewal bit NOT NULL CONSTRAINT DF_AssetCountScan_LabelRenewal DEFAULT (0);
GO

DROP PROCEDURE IF EXISTS fa.usp_AssetCount_Scan;
DROP TYPE fa.AssetCountScanList;
GO

CREATE TYPE fa.AssetCountScanList AS TABLE (
    ScanId        uniqueidentifier  NOT NULL PRIMARY KEY,
    LocationId    int               NOT NULL,
    Code          nvarchar(40)      NULL,
    Quantity      decimal(19,6)     NULL,
    Condition     tinyint           NULL,
    Description   nvarchar(400)     NULL,
    ScannedAt     datetime2(3)      NOT NULL,
    LabelRenewal  bit               NOT NULL
);
GO
