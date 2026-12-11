-- 02.15 M7 Inventarierea, pasul M7.2 (M7 3.2, decizia 3): scanarile comisiei. Fiecare scanare are ScanId-ul generat pe telefon (unic: o scanare
-- offline retrimisa nu se aplica de doua ori, M7-A2), locatia in care s-a scanat, codul citit (lipsa = bun fara eticheta), cantitatea numarata
-- (pozitiile OB pe cantitate), starea tehnica si poza (core.Attachment). ResultKind: 1 gasit pe lista locatiei · 2 gasit in alt loc · 3 extra
-- (eticheta necunoscuta in instantaneu) · 4 bun fara eticheta. Linia gasita (AssetCountLineId) primeste constatarea; extra raman pe scanare (M7.3).

CREATE TABLE fa.AssetCountScan (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCountScan PRIMARY KEY,
    AssetCountId          bigint            NOT NULL CONSTRAINT FK_AssetCountScan_Count REFERENCES fa.AssetCount(Id),
    AssetCountLineId      bigint            NULL CONSTRAINT FK_AssetCountScan_Line REFERENCES fa.AssetCountLine(Id),
    ScanId                uniqueidentifier  NOT NULL,
    LocationId            int               NOT NULL CONSTRAINT FK_AssetCountScan_Location REFERENCES core.Location(Id),
    CommitteeId           int               NOT NULL CONSTRAINT FK_AssetCountScan_Committee REFERENCES fa.AssetCountCommittee(Id),
    Code                  nvarchar(40)      NULL,
    ResultKind            tinyint           NOT NULL CONSTRAINT CK_AssetCountScan_Result CHECK (ResultKind IN (1, 2, 3, 4)),
    Quantity              decimal(19,6)     NULL CONSTRAINT CK_AssetCountScan_Quantity CHECK (Quantity IS NULL OR Quantity >= 0),
    Condition             tinyint           NULL CONSTRAINT CK_AssetCountScan_Condition CHECK (Condition IN (1, 2, 3, 4)),
    Description           nvarchar(400)     NULL,
    PhotoAttachmentId     int               NULL CONSTRAINT FK_AssetCountScan_Photo REFERENCES core.Attachment(Id),
    ScannedAt             datetime2(3)      NOT NULL,
    ReceivedAt            datetime2(3)      NOT NULL CONSTRAINT DF_AssetCountScan_ReceivedAt DEFAULT (SYSUTCDATETIME()),
    ScannedBy             int               NOT NULL,
    CONSTRAINT CK_AssetCountScan_Code CHECK ((ResultKind = 4 AND Code IS NULL AND Description IS NOT NULL) OR (ResultKind <> 4 AND Code IS NOT NULL)),
    CONSTRAINT CK_AssetCountScan_Line CHECK ((ResultKind IN (1, 2) AND AssetCountLineId IS NOT NULL) OR (ResultKind IN (3, 4) AND AssetCountLineId IS NULL))
);
CREATE UNIQUE INDEX UX_AssetCountScan_ScanId ON fa.AssetCountScan (ScanId);
CREATE INDEX IX_AssetCountScan_Count_ScannedAt ON fa.AssetCountScan (AssetCountId, ScannedAt);
CREATE INDEX IX_AssetCountScan_Line ON fa.AssetCountScan (AssetCountLineId) WHERE AssetCountLineId IS NOT NULL;
CREATE INDEX IX_AssetCountScan_Location ON fa.AssetCountScan (LocationId);
CREATE INDEX IX_AssetCountScan_Committee ON fa.AssetCountScan (CommitteeId);
CREATE INDEX IX_AssetCountScan_Photo ON fa.AssetCountScan (PhotoAttachmentId) WHERE PhotoAttachmentId IS NOT NULL;
GO

-- Lotul de scanari trimis de telefon (unul sau mai multe, in ordinea ScannedAt).
CREATE TYPE fa.AssetCountScanList AS TABLE (
    ScanId       uniqueidentifier  NOT NULL PRIMARY KEY,
    LocationId   int               NOT NULL,
    Code         nvarchar(40)      NULL,
    Quantity     decimal(19,6)     NULL,
    Condition    tinyint           NULL,
    Description  nvarchar(400)     NULL,
    ScannedAt    datetime2(3)      NOT NULL
);
GO
