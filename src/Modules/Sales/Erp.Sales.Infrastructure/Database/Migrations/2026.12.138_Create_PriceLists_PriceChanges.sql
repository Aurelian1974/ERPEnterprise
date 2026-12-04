-- Vanzari V2.1 (02.03, V2 3.1–3.4, 3.10 si 7): regulile de rotunjire, listele de preturi (generale si proprii partenerului), liniile cu istoric complet
-- (permanente si temporare, praguri de cantitate in UM de baza) si modificarile de pret programate si aprobate (seria interna MPV).
-- Tinta liniei e varianta (nivelul 1) sau modelul (nivelul 3); nivelul 2, grupa de valori a modelului, se adauga cand Nucleul are grupele de valori.
-- Cheia straina inv.Warehouse.RetailPriceListId nu se adauga aici: legatura dintre module se verifica prin contractul Vanzarilor (IPriceListQueries).

CREATE TABLE sales.PriceRoundingRule (
    Id         int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PriceRoundingRule PRIMARY KEY,
    Code       nvarchar(20)      NOT NULL,
    CodeKey    AS UPPER(Code) PERSISTED,
    Name       nvarchar(100)     NOT NULL,
    Step       decimal(19,6)     NOT NULL,
    Ending     decimal(19,6)     NULL,
    Direction  tinyint           NOT NULL,   -- 1 la cel mai apropiat (jumatatea in sus), 2 in sus, 3 in jos
    IsSystem   bit               NOT NULL CONSTRAINT DF_PriceRoundingRule_IsSystem DEFAULT (0),
    IsActive   bit               NOT NULL CONSTRAINT DF_PriceRoundingRule_IsActive DEFAULT (1),
    CreatedAt  datetime2(3)      NOT NULL CONSTRAINT DF_PriceRoundingRule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy  int               NOT NULL,
    ModifiedAt datetime2(3)      NULL,
    ModifiedBy int               NULL,
    RowVersion rowversion        NOT NULL,
    CONSTRAINT CK_PriceRoundingRule_Values CHECK (Step > 0 AND Direction BETWEEN 1 AND 3 AND (Ending IS NULL OR (Ending >= 0 AND Ending < Step))),
    -- Terminatia are sens doar rotunjind in sus sau in jos (V2 3.2).
    CONSTRAINT CK_PriceRoundingRule_Ending CHECK (Ending IS NULL OR Direction IN (2, 3))
);
CREATE UNIQUE INDEX UX_PriceRoundingRule_Code ON sales.PriceRoundingRule (CodeKey);
GO

CREATE TABLE sales.PriceList (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PriceList PRIMARY KEY,
    CompanyId         int               NOT NULL CONSTRAINT FK_PriceList_Company REFERENCES core.Company (Id),
    Code              nvarchar(20)      NOT NULL,
    CodeKey           AS UPPER(Code) PERSISTED,
    Name              nvarchar(100)     NOT NULL,
    Kind              tinyint           NOT NULL,   -- 1 vanzare, 2 cu amanuntul
    CurrencyCode      char(3)           NOT NULL CONSTRAINT FK_PriceList_Currency REFERENCES core.Currency (Code),
    PricesIncludeVat  bit               NOT NULL CONSTRAINT DF_PriceList_PricesIncludeVat DEFAULT (0),
    ParentPriceListId int               NULL CONSTRAINT FK_PriceList_Parent REFERENCES sales.PriceList (Id),
    ParentAdjustPct   decimal(9,4)      NOT NULL CONSTRAINT DF_PriceList_ParentAdjustPct DEFAULT (0),
    RoundingRuleId    int               NULL CONSTRAINT FK_PriceList_Rounding REFERENCES sales.PriceRoundingRule (Id),
    PrecisionPolicyId int               NULL CONSTRAINT FK_PriceList_Precision REFERENCES core.PrecisionPolicy (Id),
    RequiresApproval  bit               NOT NULL CONSTRAINT DF_PriceList_RequiresApproval DEFAULT (0),
    ValidFrom         date              NOT NULL,
    ValidTo           date              NULL,
    PartnerId         int               NULL CONSTRAINT FK_PriceList_Partner REFERENCES core.Partner (Id),
    IsDefault         bit               NOT NULL CONSTRAINT DF_PriceList_IsDefault DEFAULT (0),
    IsActive          bit               NOT NULL CONSTRAINT DF_PriceList_IsActive DEFAULT (1),
    Notes             nvarchar(500)     NULL,
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_PriceList_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    ModifiedAt        datetime2(3)      NULL,
    ModifiedBy        int               NULL,
    RowVersion        rowversion        NOT NULL,
    CONSTRAINT CK_PriceList_Kind CHECK (Kind IN (1, 2)),
    -- Lista cu amanuntul e in lei, cu TVA inclus (52107); lista proprie a partenerului si cea implicita sunt de vanzare.
    CONSTRAINT CK_PriceList_Retail CHECK (Kind = 1 OR (CurrencyCode = 'RON' AND PricesIncludeVat = 1 AND PartnerId IS NULL AND IsDefault = 0)),
    CONSTRAINT CK_PriceList_Adjust CHECK (ParentAdjustPct BETWEEN -90 AND 500 AND (ParentPriceListId IS NOT NULL OR ParentAdjustPct = 0)),
    CONSTRAINT CK_PriceList_Parent CHECK (ParentPriceListId IS NULL OR ParentPriceListId <> Id),
    CONSTRAINT CK_PriceList_Dates CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom),
    CONSTRAINT CK_PriceList_Default CHECK (IsDefault = 0 OR (PartnerId IS NULL AND IsActive = 1))
);
CREATE UNIQUE INDEX UX_PriceList_Code ON sales.PriceList (CompanyId, CodeKey);
CREATE UNIQUE INDEX UX_PriceList_Partner ON sales.PriceList (CompanyId, PartnerId, CurrencyCode) WHERE PartnerId IS NOT NULL AND IsActive = 1;
CREATE UNIQUE INDEX UX_PriceList_Default ON sales.PriceList (CompanyId, CurrencyCode) WHERE IsDefault = 1 AND IsActive = 1 AND Kind = 1;
CREATE INDEX IX_PriceList_Company ON sales.PriceList (CompanyId, Kind, IsActive);
GO

CREATE TABLE sales.PriceChange (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PriceChange PRIMARY KEY,
    CompanyId         int               NOT NULL CONSTRAINT FK_PriceChange_Company REFERENCES core.Company (Id),
    Number            nvarchar(40)      NOT NULL,
    PriceListId       int               NOT NULL CONSTRAINT FK_PriceChange_PriceList REFERENCES sales.PriceList (Id),
    Name              nvarchar(150)     NOT NULL,
    EffectiveFrom     date              NOT NULL,
    EffectiveTo       date              NULL,
    Method            tinyint           NOT NULL,   -- 1 procent, 2 suma, 3 pret nou pe rand, 4 copiere din alta lista cu procent
    Value             decimal(19,6)     NULL,
    SourcePriceListId int               NULL CONSTRAINT FK_PriceChange_Source REFERENCES sales.PriceList (Id),
    RoundingRuleId    int               NULL CONSTRAINT FK_PriceChange_Rounding REFERENCES sales.PriceRoundingRule (Id),
    FilterItemGroupId int               NULL CONSTRAINT FK_PriceChange_ItemGroup REFERENCES core.ItemGroup (Id),
    FilterItemId      int               NULL CONSTRAINT FK_PriceChange_Item REFERENCES core.Item (Id),
    Status            tinyint           NOT NULL CONSTRAINT DF_PriceChange_Status DEFAULT (1),   -- 1 ciorna, 2 de aprobat, 3 aprobata, 4 aplicata, 9 anulata
    PreparedBy        int               NOT NULL CONSTRAINT FK_PriceChange_PreparedBy REFERENCES core.[User] (Id),
    SubmittedAt       datetime2(3)      NULL,
    ApprovedBy        int               NULL CONSTRAINT FK_PriceChange_ApprovedBy REFERENCES core.[User] (Id),
    ApprovedAt        datetime2(3)      NULL,
    AppliedAt         datetime2(3)      NULL,
    CancelledAt       datetime2(3)      NULL,
    Notes             nvarchar(500)     NULL,
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_PriceChange_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    ModifiedAt        datetime2(3)      NULL,
    ModifiedBy        int               NULL,
    RowVersion        rowversion        NOT NULL,
    CONSTRAINT CK_PriceChange_Method CHECK (Method BETWEEN 1 AND 4 AND (Method = 3 OR Value IS NOT NULL) AND (Method <> 4 OR SourcePriceListId IS NOT NULL)),
    CONSTRAINT CK_PriceChange_Status CHECK (Status IN (1, 2, 3, 4, 9)),
    CONSTRAINT CK_PriceChange_Dates CHECK (EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom)
);
CREATE UNIQUE INDEX UX_PriceChange_Number ON sales.PriceChange (CompanyId, Number);
CREATE INDEX IX_PriceChange_Due ON sales.PriceChange (Status, EffectiveFrom) WHERE Status = 3;
CREATE INDEX IX_PriceChange_List ON sales.PriceChange (PriceListId, Status);
GO

CREATE TABLE sales.PriceChangeLine (
    Id              bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PriceChangeLine PRIMARY KEY,
    PriceChangeId   int               NOT NULL CONSTRAINT FK_PriceChangeLine_PriceChange REFERENCES sales.PriceChange (Id),
    ItemVariantId   int               NULL CONSTRAINT FK_PriceChangeLine_Variant REFERENCES core.ItemVariant (Id),
    ItemId          int               NULL CONSTRAINT FK_PriceChangeLine_Item REFERENCES core.Item (Id),
    MinQty          decimal(19,6)     NOT NULL CONSTRAINT DF_PriceChangeLine_MinQty DEFAULT (0),
    OldPrice        decimal(19,6)     NULL,
    CalculatedPrice decimal(19,6)     NULL,
    NewPrice        decimal(19,6)     NOT NULL,
    MinPrice        decimal(19,6)     NULL,
    UnitCostRon     decimal(19,6)     NULL,
    IsExcluded      bit               NOT NULL CONSTRAINT DF_PriceChangeLine_IsExcluded DEFAULT (0),
    CONSTRAINT CK_PriceChangeLine_Target CHECK ((ItemVariantId IS NOT NULL AND ItemId IS NULL) OR (ItemVariantId IS NULL AND ItemId IS NOT NULL)),
    CONSTRAINT CK_PriceChangeLine_Values CHECK (MinQty >= 0 AND NewPrice >= 0 AND (MinPrice IS NULL OR MinPrice >= 0))
);
CREATE INDEX IX_PriceChangeLine_Change ON sales.PriceChangeLine (PriceChangeId);
GO

CREATE TABLE sales.PriceListLine (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PriceListLine PRIMARY KEY,
    PriceListId   int               NOT NULL CONSTRAINT FK_PriceListLine_PriceList REFERENCES sales.PriceList (Id),
    ItemVariantId int               NULL CONSTRAINT FK_PriceListLine_Variant REFERENCES core.ItemVariant (Id),
    ItemId        int               NULL CONSTRAINT FK_PriceListLine_Item REFERENCES core.Item (Id),
    TargetKind    AS (CASE WHEN ItemVariantId IS NOT NULL THEN CONVERT(tinyint, 1) ELSE CONVERT(tinyint, 3) END) PERSISTED,
    TargetKey     AS (CONVERT(bigint, ISNULL(ItemVariantId, 0)) * 4294967296 + CONVERT(bigint, ISNULL(ItemId, 0))) PERSISTED,
    MinQty        decimal(19,6)     NOT NULL CONSTRAINT DF_PriceListLine_MinQty DEFAULT (0),
    Price         decimal(19,6)     NOT NULL,
    MinPrice      decimal(19,6)     NULL,
    ValidFrom     date              NOT NULL,
    ValidTo       date              NULL,
    IsTemporary   bit               NOT NULL CONSTRAINT DF_PriceListLine_IsTemporary DEFAULT (0),
    PriceChangeId int               NULL CONSTRAINT FK_PriceListLine_PriceChange REFERENCES sales.PriceChange (Id),
    ReasonCodeId  int               NULL CONSTRAINT FK_PriceListLine_Reason REFERENCES sales.ReasonCode (Id),
    Notes         nvarchar(300)     NULL,
    CreatedAt     datetime2(3)      NOT NULL CONSTRAINT DF_PriceListLine_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy     int               NOT NULL,
    ModifiedAt    datetime2(3)      NULL,
    ModifiedBy    int               NULL,
    RowVersion    rowversion        NOT NULL,
    CONSTRAINT CK_PriceListLine_Target CHECK ((ItemVariantId IS NOT NULL AND ItemId IS NULL) OR (ItemVariantId IS NULL AND ItemId IS NOT NULL)),
    CONSTRAINT CK_PriceListLine_Values CHECK (MinQty >= 0 AND Price >= 0 AND (MinPrice IS NULL OR MinPrice >= 0)),
    CONSTRAINT CK_PriceListLine_Dates CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom),
    CONSTRAINT CK_PriceListLine_Temporary CHECK (IsTemporary = 0 OR ValidTo IS NOT NULL),
    CONSTRAINT UQ_PriceListLine UNIQUE (PriceListId, TargetKey, MinQty, ValidFrom, IsTemporary)
);
CREATE INDEX IX_PriceListLine_Variant ON sales.PriceListLine (ItemVariantId, PriceListId, ValidFrom)
    INCLUDE (MinQty, Price, MinPrice, ValidTo, IsTemporary) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_PriceListLine_Item ON sales.PriceListLine (ItemId, PriceListId, ValidFrom)
    INCLUDE (MinQty, Price, MinPrice, ValidTo, IsTemporary) WHERE ItemVariantId IS NULL;
GO

-- Lista din conditiile clientului si din grupa comerciala (coloanele exista din V1.1 si V1.2).
ALTER TABLE sales.CustomerTerms ADD CONSTRAINT FK_CustomerTerms_PriceList FOREIGN KEY (PriceListId) REFERENCES sales.PriceList (Id);
ALTER TABLE sales.CustomerGroup ADD CONSTRAINT FK_CustomerGroup_PriceList FOREIGN KEY (PriceListId) REFERENCES sales.PriceList (Id);
GO

-- Data pretului (V2 3.10): 1 data documentului, 2 data de livrare ceruta pe linie.
ALTER TABLE sales.SalesSettings ADD PriceDateBasis tinyint NOT NULL CONSTRAINT DF_SalesSettings_PriceDateBasis DEFAULT (1)
    CONSTRAINT CK_SalesSettings_PriceDateBasis CHECK (PriceDateBasis IN (1, 2));
GO

-- Liniile pentru care se cauta pretul (sales.usp_Price_Resolve): cheia liniei, varianta, UM-ul liniei, cantitatea si data pretului.
CREATE TYPE sales.PriceRequestLineList AS TABLE (
    LineKey       int            NOT NULL PRIMARY KEY,
    ItemVariantId int            NOT NULL,
    UomId         int            NULL,
    Qty           decimal(19,6)  NOT NULL,
    PriceDate     date           NOT NULL
);
GO

-- Randurile unei modificari de pret trimise de aplicatie (tinta, prag, pretul nou si costul curent, informativ).
CREATE TYPE sales.PriceChangeLineList AS TABLE (
    ItemVariantId int            NULL,
    ItemId        int            NULL,
    MinQty        decimal(19,6)  NOT NULL,
    OldPrice      decimal(19,6)  NULL,
    CalculatedPrice decimal(19,6) NULL,
    NewPrice      decimal(19,6)  NOT NULL,
    MinPrice      decimal(19,6)  NULL,
    UnitCostRon   decimal(19,6)  NULL,
    IsExcluded    bit            NOT NULL
);
GO
