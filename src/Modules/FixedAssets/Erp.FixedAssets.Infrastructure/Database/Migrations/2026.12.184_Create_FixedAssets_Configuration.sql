-- Mijloace fixe M1 (02.15, M1 3 si 7): catalogul HG 2139/2004, profilurile si regimurile de amortizare, nomenclatoarele, seriile numerelor de inventar,
-- grupele firmei cu regimurile lor, pragul de incadrare si setarile firmei. Catalogul, profilurile si nomenclatoarele sunt ale instalarii; restul pe firma.
-- Conturile grupelor sunt coduri (planul e al Finantelor, fara FK intre scheme, SQL-16); se valideaza la salvare prin IGlAccountValidator.

-- Catalogul HG 2139/2004 (3.4): arbore grupa -> subgrupa -> clasa -> subclasa -> familie. Se alege orice nod cu durata (IsSelectable, decizia de pornire 4).
CREATE TABLE fa.AssetClassification (
    Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetClassification PRIMARY KEY,
    Code            varchar(20)       NOT NULL,
    CodeKey         AS UPPER(Code) PERSISTED,
    ParentId        int               NULL CONSTRAINT FK_AssetClassification_Parent REFERENCES fa.AssetClassification(Id),
    [Level]         tinyint           NOT NULL CONSTRAINT CK_AssetClassification_Level CHECK ([Level] BETWEEN 1 AND 7),
    Name            nvarchar(2000)    NOT NULL,   -- denumirile oficiale au pana la 1.404 caractere
    NameSearch      AS (Name COLLATE Latin1_General_100_CI_AI_SC_UTF8) PERSISTED,   -- SQL-25
    IsSelectable    AS (CAST(CASE WHEN MinLifeYears IS NOT NULL THEN 1 ELSE 0 END AS bit)) PERSISTED,
    MinLifeYears    decimal(5,2)      NULL,
    MaxLifeYears    decimal(5,2)      NULL,
    FiscalCategory  tinyint           NOT NULL CONSTRAINT CK_AssetClassification_FiscalCategory CHECK (FiscalCategory BETWEEN 1 AND 4),
    ValidFrom       date              NOT NULL,
    ValidTo         date              NULL,
    Source          nvarchar(100)     NOT NULL,
    IsSeed          bit               NOT NULL CONSTRAINT DF_AssetClassification_IsSeed DEFAULT (0),
    CreatedAt       datetime2(3)      NOT NULL CONSTRAINT DF_AssetClassification_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy       int               NOT NULL,
    ModifiedAt      datetime2(3)      NULL,
    ModifiedBy      int               NULL,
    RowVersion      rowversion        NOT NULL,
    CONSTRAINT CK_AssetClassification_Life CHECK ((MinLifeYears IS NULL AND MaxLifeYears IS NULL)
        OR (MinLifeYears > 0 AND MaxLifeYears IS NOT NULL AND MinLifeYears <= MaxLifeYears)),
    CONSTRAINT CK_AssetClassification_Validity CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom)
);
CREATE UNIQUE INDEX UX_AssetClassification_CodeKey ON fa.AssetClassification (CodeKey);
CREATE INDEX IX_AssetClassification_Parent ON fa.AssetClassification (ParentId);
-- Cautarea dupa denumire e pe fragment (LIKE '%text%', ca la NC8), deci fara index pe NameSearch; dupa cod se cauta pe CodeKey.

-- Randurile seed-ului catalogului (generat din textul oficial, fa.usp_AssetClassification_SeedMerge).
CREATE TYPE fa.AssetClassificationSeedList AS TABLE (
    Code            varchar(20)   NOT NULL PRIMARY KEY,
    [Level]         tinyint       NOT NULL,
    Name            nvarchar(2000) NOT NULL,
    MinLifeYears    decimal(5,2)  NULL,
    MaxLifeYears    decimal(5,2)  NULL,
    FiscalCategory  tinyint       NOT NULL
);

-- Regimurile de amortizare (3.6): nomenclator inchis, livrat.
CREATE TABLE fa.AssetBookType (
    Code        varchar(4)    NOT NULL CONSTRAINT PK_AssetBookType PRIMARY KEY,
    Name        nvarchar(60)  NOT NULL,
    IsPosted    bit           NOT NULL,
    BookMask    tinyint       NOT NULL CONSTRAINT CK_AssetBookType_Mask CHECK (BookMask IN (1, 2, 4)),
    SortOrder   tinyint       NOT NULL
);

-- Profilurile de amortizare (3.6), la nivel de instalare; cele livrate (IsSystem) nu se modifica (65008).
CREATE TABLE fa.DepreciationProfile (
    Id                       int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DepreciationProfile PRIMARY KEY,
    Code                     varchar(20)       NOT NULL,
    CodeKey                  AS UPPER(Code) PERSISTED,
    Name                     nvarchar(100)     NOT NULL,
    Method                   tinyint           NOT NULL CONSTRAINT CK_DepreciationProfile_Method CHECK (Method BETWEEN 1 AND 5),
    DegressiveCoefficients   nvarchar(100)     NULL,
    AcceleratedFirstYearPct  decimal(5,2)      NULL CONSTRAINT CK_DepreciationProfile_Accelerated CHECK (AcceleratedFirstYearPct > 0 AND AcceleratedFirstYearPct <= 50),
    SwitchToLinear           bit               NOT NULL CONSTRAINT DF_DepreciationProfile_SwitchToLinear DEFAULT (1),
    StartConvention          tinyint           NOT NULL CONSTRAINT CK_DepreciationProfile_Start CHECK (StartConvention BETWEEN 1 AND 3),
    StopConvention           tinyint           NOT NULL CONSTRAINT CK_DepreciationProfile_Stop CHECK (StopConvention IN (1, 2)),
    RoundingMode             tinyint           NOT NULL CONSTRAINT CK_DepreciationProfile_Rounding CHECK (RoundingMode IN (1, 2)),
    UnitsBasis               nvarchar(50)      NULL,
    AllowedBooks             tinyint           NOT NULL CONSTRAINT CK_DepreciationProfile_Books CHECK (AllowedBooks BETWEEN 1 AND 7),
    DefaultLifeMonths        smallint          NULL CONSTRAINT CK_DepreciationProfile_DefaultLife CHECK (DefaultLifeMonths > 0),
    IsSystem                 bit               NOT NULL CONSTRAINT DF_DepreciationProfile_IsSystem DEFAULT (0),
    IsActive                 bit               NOT NULL CONSTRAINT DF_DepreciationProfile_IsActive DEFAULT (1),
    CreatedAt                datetime2(3)      NOT NULL CONSTRAINT DF_DepreciationProfile_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy                int               NOT NULL,
    ModifiedAt               datetime2(3)      NULL,
    ModifiedBy               int               NULL,
    RowVersion               rowversion        NOT NULL,
    CONSTRAINT CK_DepreciationProfile_Degressive CHECK (Method <> 2 OR DegressiveCoefficients IS NOT NULL),
    CONSTRAINT CK_DepreciationProfile_AcceleratedPct CHECK (Method <> 3 OR AcceleratedFirstYearPct IS NOT NULL),
    CONSTRAINT CK_DepreciationProfile_Units CHECK (Method <> 4 OR (UnitsBasis IS NOT NULL AND AllowedBooks & 2 = 0)),
    -- Jumatatea de luna e doar pentru IFRS (3.6).
    CONSTRAINT CK_DepreciationProfile_HalfMonth CHECK (StartConvention <> 3 OR AllowedBooks = 4)
);
CREATE UNIQUE INDEX UX_DepreciationProfile_CodeKey ON fa.DepreciationProfile (CodeKey);

-- Nomenclatoarele modulului (3.10).
CREATE TABLE fa.LabelFormat (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LabelFormat PRIMARY KEY,
    Code        varchar(20)       NOT NULL,
    CodeKey     AS UPPER(Code) PERSISTED,
    Name        nvarchar(100)     NOT NULL,
    Symbology   varchar(20)       NOT NULL CONSTRAINT CK_LabelFormat_Symbology CHECK (Symbology IN ('Code128', 'QR', 'DataMatrix')),
    WidthMm     decimal(6,2)      NOT NULL CONSTRAINT CK_LabelFormat_Width CHECK (WidthMm > 0),
    HeightMm    decimal(6,2)      NOT NULL CONSTRAINT CK_LabelFormat_Height CHECK (HeightMm > 0),
    Fields      varchar(200)      NOT NULL,
    Material    tinyint           NOT NULL CONSTRAINT CK_LabelFormat_Material CHECK (Material BETWEEN 1 AND 3),
    IsSystem    bit               NOT NULL CONSTRAINT DF_LabelFormat_IsSystem DEFAULT (0),
    IsActive    bit               NOT NULL CONSTRAINT DF_LabelFormat_IsActive DEFAULT (1),
    CreatedAt   datetime2(3)      NOT NULL CONSTRAINT DF_LabelFormat_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy   int               NOT NULL,
    ModifiedAt  datetime2(3)      NULL,
    ModifiedBy  int               NULL,
    RowVersion  rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_LabelFormat_CodeKey ON fa.LabelFormat (CodeKey);

CREATE TABLE fa.AcquisitionMode (
    Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AcquisitionMode PRIMARY KEY,
    Code            varchar(20)       NOT NULL,
    CodeKey         AS UPPER(Code) PERSISTED,
    Name            nvarchar(100)     NOT NULL,
    IntakeBehavior  varchar(60)       NULL,
    IsSystem        bit               NOT NULL CONSTRAINT DF_AcquisitionMode_IsSystem DEFAULT (0),
    IsActive        bit               NOT NULL CONSTRAINT DF_AcquisitionMode_IsActive DEFAULT (1),
    CreatedAt       datetime2(3)      NOT NULL CONSTRAINT DF_AcquisitionMode_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy       int               NOT NULL,
    ModifiedAt      datetime2(3)      NULL,
    ModifiedBy      int               NULL,
    RowVersion      rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_AcquisitionMode_CodeKey ON fa.AcquisitionMode (CodeKey);

-- Motivele (3.10): 1 modificare de valoare, 2 conservare, 3 iesire, 4 casare, 5 durata in afara intervalului, 6 depreciere.
CREATE TABLE fa.AssetReason (
    Id                  int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetReason PRIMARY KEY,
    Kind                tinyint           NOT NULL CONSTRAINT CK_AssetReason_Kind CHECK (Kind BETWEEN 1 AND 6),
    Code                varchar(20)       NOT NULL,
    CodeKey             AS UPPER(Code) PERSISTED,
    Name                nvarchar(100)     NOT NULL,
    RequiresAttachment  bit               NOT NULL CONSTRAINT DF_AssetReason_RequiresAttachment DEFAULT (0),
    IsSystem            bit               NOT NULL CONSTRAINT DF_AssetReason_IsSystem DEFAULT (0),
    IsActive            bit               NOT NULL CONSTRAINT DF_AssetReason_IsActive DEFAULT (1),
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_AssetReason_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy           int               NOT NULL,
    ModifiedAt          datetime2(3)      NULL,
    ModifiedBy          int               NULL,
    RowVersion          rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_AssetReason_Kind_CodeKey ON fa.AssetReason (Kind, CodeKey);

CREATE TABLE fa.AssetCondition (
    Id                  int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetCondition PRIMARY KEY,
    Code                varchar(20)       NOT NULL,
    CodeKey             AS UPPER(Code) PERSISTED,
    Name                nvarchar(100)     NOT NULL,
    SuggestsImpairment  bit               NOT NULL CONSTRAINT DF_AssetCondition_SuggestsImpairment DEFAULT (0),
    IsSystem            bit               NOT NULL CONSTRAINT DF_AssetCondition_IsSystem DEFAULT (0),
    IsActive            bit               NOT NULL CONSTRAINT DF_AssetCondition_IsActive DEFAULT (1),
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_AssetCondition_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy           int               NOT NULL,
    ModifiedAt          datetime2(3)      NULL,
    ModifiedBy          int               NULL,
    RowVersion          rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_AssetCondition_CodeKey ON fa.AssetCondition (CodeKey);

-- Seriile numerelor de inventar (3.8; decizia de pornire 3): fara an, numarul nu se reia. Una implicita pe firma, optional una pe grupa.
CREATE TABLE fa.InventoryNumberSeries (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_InventoryNumberSeries PRIMARY KEY,
    CompanyId   int               NOT NULL CONSTRAINT FK_InventoryNumberSeries_Company REFERENCES core.Company(Id),
    Kind        tinyint           NOT NULL CONSTRAINT CK_InventoryNumberSeries_Kind CHECK (Kind IN (1, 2)),   -- 1 AssetInventoryNumber, 2 InUseRecordNumber
    Prefix      nvarchar(20)      NOT NULL,
    PrefixKey   AS UPPER(Prefix) PERSISTED,
    NextNumber  bigint            NOT NULL CONSTRAINT CK_InventoryNumberSeries_Next CHECK (NextNumber >= 1),
    Padding     tinyint           NOT NULL CONSTRAINT CK_InventoryNumberSeries_Padding CHECK (Padding BETWEEN 1 AND 12),
    IsDefault   bit               NOT NULL CONSTRAINT DF_InventoryNumberSeries_IsDefault DEFAULT (0),
    IsActive    bit               NOT NULL CONSTRAINT DF_InventoryNumberSeries_IsActive DEFAULT (1),
    CreatedAt   datetime2(3)      NOT NULL CONSTRAINT DF_InventoryNumberSeries_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy   int               NOT NULL,
    ModifiedAt  datetime2(3)      NULL,
    ModifiedBy  int               NULL,
    RowVersion  rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_InventoryNumberSeries_Company_Prefix ON fa.InventoryNumberSeries (CompanyId, Kind, PrefixKey);
CREATE UNIQUE INDEX UX_InventoryNumberSeries_Default ON fa.InventoryNumberSeries (CompanyId, Kind) WHERE IsDefault = 1;

-- Grupele de mijloace fixe ale firmei (3.5).
CREATE TABLE fa.AssetGroup (
    Id                              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetGroup PRIMARY KEY,
    CompanyId                       int               NOT NULL CONSTRAINT FK_AssetGroup_Company REFERENCES core.Company(Id),
    Code                            varchar(20)       NOT NULL,
    CodeKey                         AS UPPER(Code) PERSISTED,
    Name                            nvarchar(100)     NOT NULL,
    Nature                          tinyint           NOT NULL CONSTRAINT CK_AssetGroup_Nature CHECK (Nature BETWEEN 1 AND 5),
    DefaultClassificationId         int               NULL CONSTRAINT FK_AssetGroup_Classification REFERENCES fa.AssetClassification(Id),
    AssetAccountCode                varchar(20)       NOT NULL,
    DepreciationAccountCode         varchar(20)       NULL,
    DepreciationExpenseAccountCode  varchar(20)       NULL,
    ImpairmentAccountCode           varchar(20)       NULL,
    RevaluationReserveAccountCode   varchar(20)       NULL,
    RevaluationAffectsTax           bit               NOT NULL CONSTRAINT DF_AssetGroup_RevaluationAffectsTax DEFAULT (0),
    NonDeductibleShare              decimal(5,2)      NULL CONSTRAINT CK_AssetGroup_NonDed CHECK (NonDeductibleShare BETWEEN 0 AND 100),
    FiscalDepreciationCap           decimal(19,4)     NULL CONSTRAINT CK_AssetGroup_FiscalCap CHECK (FiscalDepreciationCap > 0),
    MinCapitalizationAmount         decimal(19,4)     NULL CONSTRAINT CK_AssetGroup_MinCap CHECK (MinCapitalizationAmount >= 0),
    AllowBelowThreshold             bit               NOT NULL CONSTRAINT DF_AssetGroup_BelowThr DEFAULT (0),
    ComponentPolicy                 tinyint           NOT NULL CONSTRAINT DF_AssetGroup_Component DEFAULT (0) CONSTRAINT CK_AssetGroup_Component CHECK (ComponentPolicy BETWEEN 0 AND 2),
    TrackSerialNumber               bit               NOT NULL CONSTRAINT DF_AssetGroup_Serial DEFAULT (0),
    RequireResponsible              bit               NOT NULL CONSTRAINT DF_AssetGroup_ReqResp DEFAULT (1),
    RequireLocation                 bit               NOT NULL CONSTRAINT DF_AssetGroup_ReqLoc DEFAULT (1),
    LabelFormatId                   int               NULL CONSTRAINT FK_AssetGroup_LabelFormat REFERENCES fa.LabelFormat(Id),
    InventoryNumberSeriesId         int               NULL CONSTRAINT FK_AssetGroup_Series REFERENCES fa.InventoryNumberSeries(Id),
    IsActive                        bit               NOT NULL CONSTRAINT DF_AssetGroup_IsActive DEFAULT (1),
    CreatedAt                       datetime2(3)      NOT NULL CONSTRAINT DF_AssetGroup_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy                       int               NOT NULL,
    ModifiedAt                      datetime2(3)      NULL,
    ModifiedBy                      int               NULL,
    RowVersion                      rowversion        NOT NULL,
    CONSTRAINT CK_AssetGroup_Depreciable CHECK (Nature IN (3, 4, 5) OR DepreciationAccountCode IS NOT NULL)
);
CREATE UNIQUE INDEX UX_AssetGroup_Company_Code ON fa.AssetGroup (CompanyId, CodeKey);
CREATE INDEX IX_AssetGroup_Company_Nature ON fa.AssetGroup (CompanyId, Nature, IsActive);

-- Regimurile pe grupa (3.5): profilul si durata propusa; profilurile permise in fa.AssetGroupAllowedProfile (lipsa = toate cele permise legal).
CREATE TABLE fa.AssetGroupBook (
    Id                     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetGroupBook PRIMARY KEY,
    AssetGroupId           int               NOT NULL CONSTRAINT FK_AssetGroupBook_Group REFERENCES fa.AssetGroup(Id),
    BookCode               varchar(4)        NOT NULL CONSTRAINT FK_AssetGroupBook_Book REFERENCES fa.AssetBookType(Code),
    DepreciationProfileId  int               NOT NULL CONSTRAINT FK_AssetGroupBook_Profile REFERENCES fa.DepreciationProfile(Id),
    DefaultLifeMonths      smallint          NULL CONSTRAINT CK_AssetGroupBook_Life CHECK (DefaultLifeMonths > 0),
    StartConvention        tinyint           NULL CONSTRAINT CK_AssetGroupBook_Start CHECK (StartConvention BETWEEN 1 AND 3)
);
CREATE UNIQUE INDEX UX_AssetGroupBook_Group_Book ON fa.AssetGroupBook (AssetGroupId, BookCode);
CREATE INDEX IX_AssetGroupBook_Profile ON fa.AssetGroupBook (DepreciationProfileId);

CREATE TABLE fa.AssetGroupAllowedProfile (
    AssetGroupBookId       int NOT NULL CONSTRAINT FK_AssetGroupAllowedProfile_GroupBook REFERENCES fa.AssetGroupBook(Id),
    DepreciationProfileId  int NOT NULL CONSTRAINT FK_AssetGroupAllowedProfile_Profile REFERENCES fa.DepreciationProfile(Id),
    CONSTRAINT PK_AssetGroupAllowedProfile PRIMARY KEY (AssetGroupBookId, DepreciationProfileId)
);
CREATE INDEX IX_AssetGroupAllowedProfile_Profile ON fa.AssetGroupAllowedProfile (DepreciationProfileId);

-- Pragul de incadrare (3.7), pe firma, cu istoric.
CREATE TABLE fa.AssetThreshold (
    Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetThreshold PRIMARY KEY,
    CompanyId       int               NOT NULL CONSTRAINT FK_AssetThreshold_Company REFERENCES core.Company(Id),
    ValidFrom       date              NOT NULL,
    Amount          decimal(19,4)     NOT NULL CONSTRAINT CK_AssetThreshold_Amount CHECK (Amount > 0),
    LegalReference  nvarchar(200)     NOT NULL,
    CreatedAt       datetime2(3)      NOT NULL CONSTRAINT DF_AssetThreshold_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy       int               NOT NULL
);
CREATE UNIQUE INDEX UX_AssetThreshold_Company_ValidFrom ON fa.AssetThreshold (CompanyId, ValidFrom) INCLUDE (Amount);

-- Setarile de mijloace fixe ale firmei (3.11), un rand pe firma.
CREATE TABLE fa.FixedAssetSettings (
    Id                          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_FixedAssetSettings PRIMARY KEY,
    CompanyId                   int               NOT NULL CONSTRAINT FK_FixedAssetSettings_Company REFERENCES core.Company(Id),
    IfrsBookEnabled             bit               NOT NULL CONSTRAINT DF_FixedAssetSettings_Ifrs DEFAULT (0),
    IntakeFromInvoiceMode       tinyint           NOT NULL CONSTRAINT DF_FixedAssetSettings_IntakeMode DEFAULT (1) CONSTRAINT CK_FixedAssetSettings_IntakeMode CHECK (IntakeFromInvoiceMode BETWEEN 1 AND 3),
    AutoCommissionOnIntake      bit               NOT NULL CONSTRAINT DF_FixedAssetSettings_AutoCommission DEFAULT (0),
    DepreciationRunDay          tinyint           NOT NULL CONSTRAINT DF_FixedAssetSettings_RunDay DEFAULT (1) CONSTRAINT CK_FixedAssetSettings_RunDay CHECK (DepreciationRunDay BETWEEN 0 AND 28),
    DepreciationByCostCenter    bit               NOT NULL CONSTRAINT DF_FixedAssetSettings_ByCostCenter DEFAULT (1),
    DepreciationPostingDetail   tinyint           NOT NULL CONSTRAINT DF_FixedAssetSettings_PostingDetail DEFAULT (1) CONSTRAINT CK_FixedAssetSettings_PostingDetail CHECK (DepreciationPostingDetail IN (1, 2)),
    ConservationSuspendsBook    bit               NOT NULL CONSTRAINT DF_FixedAssetSettings_ConsBook DEFAULT (0),
    ConservationSuspendsTax     bit               NOT NULL CONSTRAINT DF_FixedAssetSettings_ConsTax DEFAULT (1),
    RevaluationMethod           tinyint           NOT NULL CONSTRAINT DF_FixedAssetSettings_RevMethod DEFAULT (1) CONSTRAINT CK_FixedAssetSettings_RevMethod CHECK (RevaluationMethod IN (1, 2)),
    RevaluationSurplusTransfer  tinyint           NOT NULL CONSTRAINT DF_FixedAssetSettings_RevTransfer DEFAULT (1) CONSTRAINT CK_FixedAssetSettings_RevTransfer CHECK (RevaluationSurplusTransfer IN (1, 2)),
    BelowThresholdPolicy        tinyint           NOT NULL CONSTRAINT DF_FixedAssetSettings_BelowThr DEFAULT (1) CONSTRAINT CK_FixedAssetSettings_BelowThr CHECK (BelowThresholdPolicy BETWEEN 1 AND 3),
    InUseTracking               tinyint           NOT NULL CONSTRAINT DF_FixedAssetSettings_InUse DEFAULT (1) CONSTRAINT CK_FixedAssetSettings_InUse CHECK (InUseTracking IN (0, 1)),
    AutoInUseFromStockIssue     bit               NOT NULL CONSTRAINT DF_FixedAssetSettings_AutoInUse DEFAULT (1),
    InUseIndividualNumbers      bit               NOT NULL CONSTRAINT DF_FixedAssetSettings_InUseNumbers DEFAULT (0),
    RequireApprovalKinds        varchar(100)      NOT NULL CONSTRAINT DF_FixedAssetSettings_Approval DEFAULT ('DISPOSAL,REVALUATION,IMPAIRMENT,RESTRUCTURE'),
    ComponentDefault            tinyint           NOT NULL CONSTRAINT DF_FixedAssetSettings_Component DEFAULT (0) CONSTRAINT CK_FixedAssetSettings_Component CHECK (ComponentDefault BETWEEN 0 AND 2),
    CountRequiresScan           bit               NOT NULL CONSTRAINT DF_FixedAssetSettings_Scan DEFAULT (0),
    IfrsEnabledAt               date              NULL,
    CreatedAt                   datetime2(3)      NOT NULL CONSTRAINT DF_FixedAssetSettings_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy                   int               NOT NULL,
    ModifiedAt                  datetime2(3)      NULL,
    ModifiedBy                  int               NULL,
    RowVersion                  rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_FixedAssetSettings_Company ON fa.FixedAssetSettings (CompanyId);
