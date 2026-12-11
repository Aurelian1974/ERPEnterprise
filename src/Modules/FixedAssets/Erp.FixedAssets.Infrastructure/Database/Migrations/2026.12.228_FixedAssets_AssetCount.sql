-- 02.15 M7 Inventarierea, pasul M7.1 (M7 2, 3.1; deciziile 1, 2): documentul de inventariere INV (fa.AssetCount) cu perimetrul (locatiile si grupele;
-- lipsa lor = toate), comisiile (centrala si cele pe locatii, cu membrii), si liniile instantaneului luat la pornire: mijloacele fixe, pozitiile de
-- obiecte de inventar in folosinta si bunurile tertilor de la data inventarului, cu locul, persoana, cantitatea si valoarea contabila asteptate, plus
-- constatarea comisiei (completata la scanare, M7.2). Status: 1 Ciorna · 2 In desfasurare · 3 Validat · 4 Inchis · 9 Anulat.

CREATE TABLE fa.AssetCount (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCount PRIMARY KEY,
    CompanyId             int               NOT NULL CONSTRAINT FK_AssetCount_Company REFERENCES core.Company(Id),
    TransactionTypeId     int               NOT NULL CONSTRAINT FK_AssetCount_TransactionType REFERENCES core.TransactionType(Id),
    Number                nvarchar(30)      NOT NULL,
    NumberKey             AS UPPER(Number) PERSISTED,
    CountDate             date              NOT NULL,
    DueDate               date              NULL,
    IncludeAssets         bit               NOT NULL,
    IncludeInUse          bit               NOT NULL,
    IncludeThirdParty     bit               NOT NULL,
    DecisionReference     nvarchar(100)     NULL,
    Status                tinyint           NOT NULL CONSTRAINT DF_AssetCount_Status DEFAULT (1)
                                            CONSTRAINT CK_AssetCount_Status CHECK (Status IN (1, 2, 3, 4, 9)),
    Notes                 nvarchar(1000)    NULL,
    StartedAt             datetime2(3)      NULL,
    StartedBy             int               NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_AssetCount_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL,
    ModifiedAt            datetime2(3)      NULL,
    ModifiedBy            int               NULL,
    RowVersion            rowversion        NOT NULL,
    CONSTRAINT CK_AssetCount_Scope CHECK (IncludeAssets = 1 OR IncludeInUse = 1 OR IncludeThirdParty = 1),
    CONSTRAINT CK_AssetCount_Due CHECK (DueDate IS NULL OR DueDate >= CountDate)
);
CREATE UNIQUE INDEX UX_AssetCount_Number ON fa.AssetCount (CompanyId, NumberKey);
CREATE INDEX IX_AssetCount_Company_Date ON fa.AssetCount (CompanyId, CountDate) INCLUDE (Status);
CREATE INDEX IX_AssetCount_TransactionType ON fa.AssetCount (TransactionTypeId);
GO

-- Perimetrul: locatiile si grupele inventariate (fara randuri = toate).
CREATE TABLE fa.AssetCountLocation (
    AssetCountId          bigint            NOT NULL CONSTRAINT FK_AssetCountLocation_Count REFERENCES fa.AssetCount(Id),
    LocationId            int               NOT NULL CONSTRAINT FK_AssetCountLocation_Location REFERENCES core.Location(Id),
    CONSTRAINT PK_AssetCountLocation PRIMARY KEY (AssetCountId, LocationId)
);
CREATE INDEX IX_AssetCountLocation_Location ON fa.AssetCountLocation (LocationId);

CREATE TABLE fa.AssetCountGroup (
    AssetCountId          bigint            NOT NULL CONSTRAINT FK_AssetCountGroup_Count REFERENCES fa.AssetCount(Id),
    AssetGroupId          int               NOT NULL CONSTRAINT FK_AssetCountGroup_Group REFERENCES fa.AssetGroup(Id),
    CONSTRAINT PK_AssetCountGroup PRIMARY KEY (AssetCountId, AssetGroupId)
);
CREATE INDEX IX_AssetCountGroup_Group ON fa.AssetCountGroup (AssetGroupId);
GO

-- Comisiile: centrala (IsCentral, cel mult una) si cele pe locatii; membrii cu presedintele; locatiile fiecarei comisii.
CREATE TABLE fa.AssetCountCommittee (
    Id                    int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCountCommittee PRIMARY KEY,
    AssetCountId          bigint            NOT NULL CONSTRAINT FK_AssetCountCommittee_Count REFERENCES fa.AssetCount(Id),
    CommitteeNo           smallint          NOT NULL,
    Name                  nvarchar(100)     NOT NULL,
    IsCentral             bit               NOT NULL
);
CREATE UNIQUE INDEX UX_AssetCountCommittee_No ON fa.AssetCountCommittee (AssetCountId, CommitteeNo);
CREATE UNIQUE INDEX UX_AssetCountCommittee_Central ON fa.AssetCountCommittee (AssetCountId) WHERE IsCentral = 1;

CREATE TABLE fa.AssetCountCommitteeMember (
    Id                    int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCountCommitteeMember PRIMARY KEY,
    CommitteeId           int               NOT NULL CONSTRAINT FK_AssetCountCommitteeMember_Committee REFERENCES fa.AssetCountCommittee(Id),
    EmployeeId            int               NOT NULL CONSTRAINT FK_AssetCountCommitteeMember_Employee REFERENCES core.Employee(Id),
    IsChair               bit               NOT NULL
);
CREATE UNIQUE INDEX UX_AssetCountCommitteeMember ON fa.AssetCountCommitteeMember (CommitteeId, EmployeeId);
CREATE INDEX IX_AssetCountCommitteeMember_Employee ON fa.AssetCountCommitteeMember (EmployeeId);

CREATE TABLE fa.AssetCountCommitteeLocation (
    CommitteeId           int               NOT NULL CONSTRAINT FK_AssetCountCommitteeLocation_Committee REFERENCES fa.AssetCountCommittee(Id),
    LocationId            int               NOT NULL CONSTRAINT FK_AssetCountCommitteeLocation_Location REFERENCES core.Location(Id),
    CONSTRAINT PK_AssetCountCommitteeLocation PRIMARY KEY (CommitteeId, LocationId)
);
CREATE INDEX IX_AssetCountCommitteeLocation_Location ON fa.AssetCountCommitteeLocation (LocationId);
GO

-- Liniile: LineKind 1 mijloc fix · 2 pozitie de obiect de inventar · 3 bun al tertilor (exact una dintre sursele de mai jos). CheckMode 1 scanare,
-- 2 verificare documentara (necorporale, terenuri, investitii in curs, M7 regula 6). Constatarea (FoundQuantity, FoundLocationId, Condition, ScannedAt)
-- se completeaza in M7.2; o linie fara constatare e „nescanata” si se poate reimprospata.
CREATE TABLE fa.AssetCountLine (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCountLine PRIMARY KEY,
    AssetCountId          bigint            NOT NULL CONSTRAINT FK_AssetCountLine_Count REFERENCES fa.AssetCount(Id),
    LineKind              tinyint           NOT NULL CONSTRAINT CK_AssetCountLine_Kind CHECK (LineKind IN (1, 2, 3)),
    AssetId               bigint            NULL CONSTRAINT FK_AssetCountLine_Asset REFERENCES fa.Asset(Id),
    InUseRecordId         bigint            NULL CONSTRAINT FK_AssetCountLine_Record REFERENCES fa.InUseRecord(Id),
    ThirdPartyAssetId     bigint            NULL CONSTRAINT FK_AssetCountLine_ThirdParty REFERENCES fa.ThirdPartyAsset(Id),
    LabelCode             nvarchar(40)      NOT NULL,
    LabelCodeKey          AS UPPER(LabelCode) PERSISTED,
    Name                  nvarchar(200)     NOT NULL,
    ExpectedLocationId    int               NULL CONSTRAINT FK_AssetCountLine_ExpectedLocation REFERENCES core.Location(Id),
    ExpectedEmployeeId    int               NULL CONSTRAINT FK_AssetCountLine_ExpectedEmployee REFERENCES core.Employee(Id),
    ExpectedQuantity      decimal(19,6)     NOT NULL,
    BookValue             decimal(19,2)     NOT NULL,
    CheckMode             tinyint           NOT NULL CONSTRAINT CK_AssetCountLine_CheckMode CHECK (CheckMode IN (1, 2)),
    IsConserved           bit               NOT NULL CONSTRAINT DF_AssetCountLine_IsConserved DEFAULT (0),
    FoundQuantity         decimal(19,6)     NULL,
    FoundLocationId       int               NULL CONSTRAINT FK_AssetCountLine_FoundLocation REFERENCES core.Location(Id),
    Condition             tinyint           NULL CONSTRAINT CK_AssetCountLine_Condition CHECK (Condition IN (1, 2, 3, 4)),
    LabelRenewal          bit               NOT NULL CONSTRAINT DF_AssetCountLine_LabelRenewal DEFAULT (0),
    CommitteeId           int               NULL CONSTRAINT FK_AssetCountLine_Committee REFERENCES fa.AssetCountCommittee(Id),
    ScannedAt             datetime2(3)      NULL,
    ScannedBy             int               NULL,
    Notes                 nvarchar(500)     NULL,
    CONSTRAINT CK_AssetCountLine_Source CHECK (
        (LineKind = 1 AND AssetId IS NOT NULL AND InUseRecordId IS NULL AND ThirdPartyAssetId IS NULL)
        OR (LineKind = 2 AND AssetId IS NULL AND InUseRecordId IS NOT NULL AND ThirdPartyAssetId IS NULL)
        OR (LineKind = 3 AND AssetId IS NULL AND InUseRecordId IS NULL AND ThirdPartyAssetId IS NOT NULL)),
    CONSTRAINT CK_AssetCountLine_Found CHECK (FoundQuantity IS NULL OR FoundQuantity >= 0)
);
CREATE UNIQUE INDEX UX_AssetCountLine_Asset ON fa.AssetCountLine (AssetCountId, AssetId) WHERE AssetId IS NOT NULL;
CREATE UNIQUE INDEX UX_AssetCountLine_Record ON fa.AssetCountLine (AssetCountId, InUseRecordId) WHERE InUseRecordId IS NOT NULL;
CREATE UNIQUE INDEX UX_AssetCountLine_ThirdParty ON fa.AssetCountLine (AssetCountId, ThirdPartyAssetId) WHERE ThirdPartyAssetId IS NOT NULL;
CREATE INDEX IX_AssetCountLine_Count_Location ON fa.AssetCountLine (AssetCountId, ExpectedLocationId) INCLUDE (LineKind, FoundQuantity, ScannedAt);
CREATE INDEX IX_AssetCountLine_Count_Label ON fa.AssetCountLine (AssetCountId, LabelCodeKey);
CREATE INDEX IX_AssetCountLine_Asset ON fa.AssetCountLine (AssetId) WHERE AssetId IS NOT NULL;
CREATE INDEX IX_AssetCountLine_Record ON fa.AssetCountLine (InUseRecordId) WHERE InUseRecordId IS NOT NULL;
CREATE INDEX IX_AssetCountLine_ThirdParty ON fa.AssetCountLine (ThirdPartyAssetId) WHERE ThirdPartyAssetId IS NOT NULL;
CREATE INDEX IX_AssetCountLine_ExpectedLocation ON fa.AssetCountLine (ExpectedLocationId) WHERE ExpectedLocationId IS NOT NULL;
CREATE INDEX IX_AssetCountLine_ExpectedEmployee ON fa.AssetCountLine (ExpectedEmployeeId) WHERE ExpectedEmployeeId IS NOT NULL;
CREATE INDEX IX_AssetCountLine_FoundLocation ON fa.AssetCountLine (FoundLocationId) WHERE FoundLocationId IS NOT NULL;
CREATE INDEX IX_AssetCountLine_Committee ON fa.AssetCountLine (CommitteeId) WHERE CommitteeId IS NOT NULL;
GO

-- Listele salvarii ciornei.
CREATE TYPE fa.IntIdList AS TABLE (
    Id  int  NOT NULL PRIMARY KEY
);
GO

CREATE TYPE fa.AssetCountCommitteeList AS TABLE (
    CommitteeNo  smallint       NOT NULL PRIMARY KEY,
    Name         nvarchar(100)  NOT NULL,
    IsCentral    bit            NOT NULL
);
GO

CREATE TYPE fa.AssetCountMemberList AS TABLE (
    CommitteeNo  smallint  NOT NULL,
    EmployeeId   int       NOT NULL,
    IsChair      bit       NOT NULL,
    PRIMARY KEY (CommitteeNo, EmployeeId)
);
GO

CREATE TYPE fa.AssetCountCommitteeLocationList AS TABLE (
    CommitteeNo  smallint  NOT NULL,
    LocationId   int       NOT NULL,
    PRIMARY KEY (CommitteeNo, LocationId)
);
GO
