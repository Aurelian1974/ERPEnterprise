-- 02.15 M2 Registrul si intrarile (M2 3.1–3.4, 7): fisa, regimurile, locul cu istoric, jurnalul valorilor cu vederea indexata a valorilor
-- curente si intrarea (antet, linii, regimurile liniei). Investitia in curs, PIF-ul si preluarea initiala vin cu pasii lor (M2.3, M2.5, M2.6).

-- Fisa (3.1): bunul concret, cantitate 1. Valorile nu stau aici, ci in fa.AssetLedger. Status: 0 Ciorna (fisa unei intrari nevalidate, fara numar;
-- precizare la 3.1) · 1 In curs de punere in functiune · 2 In functiune · 3 In conservare · 4 Amortizata complet · 7 Compusa · 8 Iesita · 9 Anulata.
CREATE TABLE fa.Asset (
    Id                       bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Asset PRIMARY KEY,
    CompanyId                int               NOT NULL CONSTRAINT FK_Asset_Company REFERENCES core.Company(Id),
    InventoryNumber          nvarchar(30)      NULL,
    InventoryNumberKey       AS UPPER(InventoryNumber) PERSISTED,
    PreviousInventoryNumber  nvarchar(30)      NULL,
    Name                     nvarchar(200)     NOT NULL,
    NameSearch               AS (Name COLLATE Latin1_General_100_CI_AI_SC_UTF8) PERSISTED,   -- SQL-25
    ItemId                   int               NULL CONSTRAINT FK_Asset_Item REFERENCES core.Item(Id),
    ItemVariantId            int               NULL CONSTRAINT FK_Asset_ItemVariant REFERENCES core.ItemVariant(Id),
    AssetGroupId             int               NOT NULL CONSTRAINT FK_Asset_Group REFERENCES fa.AssetGroup(Id),
    ClassificationId         int               NULL CONSTRAINT FK_Asset_Classification REFERENCES fa.AssetClassification(Id),
    AcquisitionModeId        int               NOT NULL CONSTRAINT FK_Asset_AcquisitionMode REFERENCES fa.AcquisitionMode(Id),
    Status                   tinyint           NOT NULL CONSTRAINT CK_Asset_Status CHECK (Status IN (0, 1, 2, 3, 4, 7, 8, 9)),
    IntakeDate               date              NOT NULL,
    CommissioningDate        date              NULL,
    DisposalDate             date              NULL,
    ParentAssetId            bigint            NULL CONSTRAINT FK_Asset_Parent REFERENCES fa.Asset(Id),
    ComponentNo              smallint          NULL CONSTRAINT CK_Asset_ComponentNo CHECK (ComponentNo > 0),
    SerialNumber             nvarchar(100)     NULL,
    ManufactureYear          smallint          NULL CONSTRAINT CK_Asset_ManufactureYear CHECK (ManufactureYear BETWEEN 1900 AND 2200),
    SupplierPartnerId        int               NULL CONSTRAINT FK_Asset_Supplier REFERENCES core.Partner(Id),
    WarrantyUntil            date              NULL,
    BelowThreshold           bit               NOT NULL CONSTRAINT DF_Asset_BelowThreshold DEFAULT (0),
    IsLeased                 bit               NOT NULL CONSTRAINT DF_Asset_IsLeased DEFAULT (0),
    Notes                    nvarchar(1000)    NULL,
    CreatedAt                datetime2(3)      NOT NULL CONSTRAINT DF_Asset_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy                int               NOT NULL,
    ModifiedAt               datetime2(3)      NULL,
    ModifiedBy               int               NULL,
    RowVersion               rowversion        NOT NULL,
    CONSTRAINT CK_Asset_Number CHECK (Status = 0 OR InventoryNumber IS NOT NULL),
    CONSTRAINT CK_Asset_Component CHECK ((ParentAssetId IS NULL AND ComponentNo IS NULL) OR (ParentAssetId IS NOT NULL AND ComponentNo IS NOT NULL)),
    CONSTRAINT CK_Asset_Dates CHECK (CommissioningDate IS NULL OR CommissioningDate >= IntakeDate)
);
-- Unic in firma pe tot istoricul (M1 3.8): fisele iesite sau anulate isi pastreaza numarul.
CREATE UNIQUE INDEX UX_Asset_Company_InventoryNumber ON fa.Asset (CompanyId, InventoryNumberKey) WHERE InventoryNumber IS NOT NULL;
CREATE INDEX IX_Asset_Company_Status_Group ON fa.Asset (CompanyId, Status, AssetGroupId);
CREATE INDEX IX_Asset_Parent ON fa.Asset (ParentAssetId) WHERE ParentAssetId IS NOT NULL;
CREATE INDEX IX_Asset_Company_NameSearch ON fa.Asset (CompanyId, NameSearch);
CREATE INDEX IX_Asset_Group ON fa.Asset (AssetGroupId);
CREATE INDEX IX_Asset_Classification ON fa.Asset (ClassificationId) WHERE ClassificationId IS NOT NULL;
CREATE INDEX IX_Asset_AcquisitionMode ON fa.Asset (AcquisitionModeId);
CREATE INDEX IX_Asset_Item ON fa.Asset (ItemId) WHERE ItemId IS NOT NULL;
CREATE INDEX IX_Asset_ItemVariant ON fa.Asset (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_Asset_Supplier ON fa.Asset (SupplierPartnerId) WHERE SupplierPartnerId IS NOT NULL;
CREATE UNIQUE INDEX UX_Asset_Parent_ComponentNo ON fa.Asset (ParentAssetId, ComponentNo) WHERE ParentAssetId IS NOT NULL;
GO

-- Regimurile fisei (3.2): un rand pe fisa si regim activ al firmei; valorile curente se calculeaza din jurnal.
CREATE TABLE fa.AssetBook (
    Id                            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetBook PRIMARY KEY,
    AssetId                       bigint            NOT NULL CONSTRAINT FK_AssetBook_Asset REFERENCES fa.Asset(Id),
    BookCode                      varchar(4)        NOT NULL CONSTRAINT FK_AssetBook_Book REFERENCES fa.AssetBookType(Code),
    DepreciationProfileId         int               NOT NULL CONSTRAINT FK_AssetBook_Profile REFERENCES fa.DepreciationProfile(Id),
    UsefulLifeMonths              smallint          NOT NULL CONSTRAINT CK_AssetBook_Life CHECK (UsefulLifeMonths >= 0),
    LifeReasonId                  int               NULL CONSTRAINT FK_AssetBook_LifeReason REFERENCES fa.AssetReason(Id),
    PriorDepreciationMonths       smallint          NOT NULL CONSTRAINT DF_AssetBook_PriorMonths DEFAULT (0),
    PriorAccumulatedDepreciation  decimal(19,4)     NOT NULL CONSTRAINT DF_AssetBook_PriorDep DEFAULT (0),
    DepreciationStart             date              NULL,
    DepreciationEnd               date              NULL,
    UnitsTotal                    decimal(19,4)     NULL CONSTRAINT CK_AssetBook_Units CHECK (UnitsTotal > 0),
    SalvageValue                  decimal(19,4)     NOT NULL CONSTRAINT DF_AssetBook_Salvage DEFAULT (0),
    IsSuspended                   bit               NOT NULL CONSTRAINT DF_AssetBook_Suspended DEFAULT (0),
    CreatedAt                     datetime2(3)      NOT NULL CONSTRAINT DF_AssetBook_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy                     int               NOT NULL,
    ModifiedAt                    datetime2(3)      NULL,
    ModifiedBy                    int               NULL,
    RowVersion                    rowversion        NOT NULL,
    CONSTRAINT CK_AssetBook_Prior CHECK (PriorDepreciationMonths >= 0 AND PriorAccumulatedDepreciation >= 0 AND SalvageValue >= 0),
    CONSTRAINT CK_AssetBook_PriorLife CHECK (PriorDepreciationMonths <= UsefulLifeMonths),
    CONSTRAINT CK_AssetBook_Start CHECK (DepreciationStart IS NULL OR DAY(DepreciationStart) = 1),
    CONSTRAINT CK_AssetBook_Salvage CHECK (BookCode <> 'TAX' OR SalvageValue = 0)
);
CREATE UNIQUE INDEX UX_AssetBook_Asset_Book ON fa.AssetBook (AssetId, BookCode);
CREATE INDEX IX_AssetBook_Profile ON fa.AssetBook (DepreciationProfileId);
CREATE INDEX IX_AssetBook_LifeReason ON fa.AssetBook (LifeReasonId) WHERE LifeReasonId IS NOT NULL;
GO

-- Locul bunului cu istoric (2 regula 3): schimbat doar prin documente; ValidTo NULL = randul curent.
CREATE TABLE fa.AssetPlacement (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetPlacement PRIMARY KEY,
    AssetId                bigint            NOT NULL CONSTRAINT FK_AssetPlacement_Asset REFERENCES fa.Asset(Id),
    ValidFrom              date              NOT NULL,
    ValidTo                date              NULL,
    LocationId             int               NULL CONSTRAINT FK_AssetPlacement_Location REFERENCES core.Location(Id),
    ResponsibleEmployeeId  int               NULL CONSTRAINT FK_AssetPlacement_Employee REFERENCES core.Employee(Id),
    CostCenterId           int               NULL CONSTRAINT FK_AssetPlacement_CostCenter REFERENCES core.DimensionValue(Id),
    DepartmentId           int               NULL CONSTRAINT FK_AssetPlacement_Department REFERENCES core.DimensionValue(Id),
    SourceDocumentType     varchar(40)       NOT NULL,
    SourceDocumentId       bigint            NOT NULL,
    CreatedAt              datetime2(3)      NOT NULL CONSTRAINT DF_AssetPlacement_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy              int               NOT NULL,
    CONSTRAINT CK_AssetPlacement_Period CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom)
);
CREATE UNIQUE INDEX UX_AssetPlacement_Asset_ValidFrom ON fa.AssetPlacement (AssetId, ValidFrom);
CREATE INDEX IX_AssetPlacement_Location ON fa.AssetPlacement (LocationId, ValidTo) WHERE LocationId IS NOT NULL;
CREATE INDEX IX_AssetPlacement_Employee ON fa.AssetPlacement (ResponsibleEmployeeId, ValidTo) WHERE ResponsibleEmployeeId IS NOT NULL;
CREATE INDEX IX_AssetPlacement_CostCenter ON fa.AssetPlacement (CostCenterId) WHERE CostCenterId IS NOT NULL;
CREATE INDEX IX_AssetPlacement_Department ON fa.AssetPlacement (DepartmentId) WHERE DepartmentId IS NOT NULL;
GO

-- Jurnalul valorilor (2 regula 2, 7): un rand pe document, fisa si regim, cu sumele cu semn. Valoarea neta = brut − amortizare − depreciere.
-- Stornarile scriu randuri cu semn opus, de acelasi tip de miscare.
CREATE TABLE fa.AssetLedger (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetLedger PRIMARY KEY,
    AssetId            bigint            NOT NULL CONSTRAINT FK_AssetLedger_Asset REFERENCES fa.Asset(Id),
    BookCode           varchar(4)        NOT NULL CONSTRAINT FK_AssetLedger_Book REFERENCES fa.AssetBookType(Code),
    PeriodDate         date              NOT NULL,
    MovementType       varchar(20)       NOT NULL,
    GrossDelta         decimal(19,4)     NOT NULL CONSTRAINT DF_AssetLedger_Gross DEFAULT (0),
    DepreciationDelta  decimal(19,4)     NOT NULL CONSTRAINT DF_AssetLedger_Depreciation DEFAULT (0),
    ImpairmentDelta    decimal(19,4)     NOT NULL CONSTRAINT DF_AssetLedger_Impairment DEFAULT (0),
    ReserveDelta       decimal(19,4)     NOT NULL CONSTRAINT DF_AssetLedger_Reserve DEFAULT (0),
    UnitsDelta         decimal(19,4)     NOT NULL CONSTRAINT DF_AssetLedger_Units DEFAULT (0),
    MonthsDelta        smallint          NOT NULL CONSTRAINT DF_AssetLedger_Months DEFAULT (0),
    DocumentType       varchar(40)       NOT NULL,
    DocumentId         bigint            NOT NULL,
    DocumentLineId     bigint            NULL,
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_AssetLedger_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy          int               NOT NULL,
    CONSTRAINT CK_AssetLedger_MovementType CHECK (MovementType IN ('INTAKE', 'ADJUST', 'DEPRECIATION', 'IMPROVEMENT', 'IMPAIRMENT', 'REVALUATION',
        'DISPOSAL', 'RECLASS', 'TRANSFER', 'COMPOSE')),
    CONSTRAINT CK_AssetLedger_Period CHECK (DAY(PeriodDate) = 1)
);
CREATE INDEX IX_AssetLedger_Asset_Book_Period ON fa.AssetLedger (AssetId, BookCode, PeriodDate)
    INCLUDE (MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, UnitsDelta, MonthsDelta);
CREATE INDEX IX_AssetLedger_Document ON fa.AssetLedger (DocumentType, DocumentId);
CREATE INDEX IX_AssetLedger_Book ON fa.AssetLedger (BookCode);
GO

-- Valorile curente pe fisa si regim (2 regula 2, SQL-15): suma jurnalului pe toate tipurile de miscare. Valoarea la o data trecuta se
-- calculeaza din jurnal (fa.usp_AssetBookValue_List).
CREATE VIEW fa.vw_AssetBookBalance
WITH SCHEMABINDING
AS
SELECT l.AssetId, l.BookCode,
       SUM(CASE WHEN l.MovementType IN ('INTAKE', 'ADJUST') THEN l.GrossDelta ELSE 0 END) AS IntakeValue,
       SUM(CASE WHEN l.MovementType = 'IMPROVEMENT' THEN l.GrossDelta ELSE 0 END) AS ImprovementValue,
       SUM(l.GrossDelta) AS GrossValue,
       SUM(l.DepreciationDelta) AS AccumulatedDepreciation,
       SUM(l.ImpairmentDelta) AS Impairment,
       SUM(l.ReserveDelta) AS RevaluationReserve,
       SUM(l.UnitsDelta) AS UnitsUsed,
       SUM(CAST(l.MonthsDelta AS int)) AS DepreciatedMonths,
       COUNT_BIG(*) AS EntryCount
FROM fa.AssetLedger AS l
GROUP BY l.AssetId, l.BookCode;
GO
CREATE UNIQUE CLUSTERED INDEX UX_vw_AssetBookBalance ON fa.vw_AssetBookBalance (AssetId, BookCode);
GO

-- Intrarea de mijloc fix (3.4). Status: 1 Ciorna · 2 Validata · 3 Stornata · 4 Anulata (ciorna renuntata).
CREATE TABLE fa.AssetIntake (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetIntake PRIMARY KEY,
    CompanyId              int               NOT NULL CONSTRAINT FK_AssetIntake_Company REFERENCES core.Company(Id),
    TransactionTypeId      int               NOT NULL CONSTRAINT FK_AssetIntake_TransactionType REFERENCES core.TransactionType(Id),
    Number                 nvarchar(30)      NULL,
    NumberKey              AS UPPER(Number) PERSISTED,
    DocumentDate           date              NOT NULL,
    AccountingDate         date              NOT NULL,
    AcquisitionModeId      int               NOT NULL CONSTRAINT FK_AssetIntake_AcquisitionMode REFERENCES fa.AcquisitionMode(Id),
    PartnerId              int               NULL CONSTRAINT FK_AssetIntake_Partner REFERENCES core.Partner(Id),
    SourceDocumentRef      nvarchar(100)     NULL,
    CurrencyCode           char(3)           NULL CONSTRAINT FK_AssetIntake_Currency REFERENCES core.Currency(Code),
    ExchangeRate           decimal(19,8)     NULL CONSTRAINT CK_AssetIntake_Rate CHECK (ExchangeRate > 0),
    CommissionImmediately  bit               NOT NULL CONSTRAINT DF_AssetIntake_Commission DEFAULT (0),
    Status                 tinyint           NOT NULL CONSTRAINT DF_AssetIntake_Status DEFAULT (1) CONSTRAINT CK_AssetIntake_Status CHECK (Status BETWEEN 1 AND 4),
    Notes                  nvarchar(1000)    NULL,
    ValidatedAt            datetime2(3)      NULL,
    ValidatedBy            int               NULL,
    ReversalDate           date              NULL,
    ReversalReason         nvarchar(500)     NULL,
    ReversedAt             datetime2(3)      NULL,
    ReversedBy             int               NULL,
    CreatedAt              datetime2(3)      NOT NULL CONSTRAINT DF_AssetIntake_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy              int               NOT NULL,
    ModifiedAt             datetime2(3)      NULL,
    ModifiedBy             int               NULL,
    RowVersion             rowversion        NOT NULL,
    CONSTRAINT CK_AssetIntake_Number CHECK (Status IN (1, 4) OR Number IS NOT NULL),
    CONSTRAINT CK_AssetIntake_Reversal CHECK (Status <> 3 OR ReversalDate IS NOT NULL)
);
CREATE UNIQUE INDEX UX_AssetIntake_Company_Number ON fa.AssetIntake (CompanyId, NumberKey) WHERE Number IS NOT NULL;
CREATE INDEX IX_AssetIntake_Company_Date ON fa.AssetIntake (CompanyId, DocumentDate);
CREATE INDEX IX_AssetIntake_TransactionType ON fa.AssetIntake (TransactionTypeId);
CREATE INDEX IX_AssetIntake_AcquisitionMode ON fa.AssetIntake (AcquisitionModeId);
CREATE INDEX IX_AssetIntake_Partner ON fa.AssetIntake (PartnerId) WHERE PartnerId IS NOT NULL;
GO

-- Linia intrarii = o fisa (2 regula 1). Fisa (Status 0, fara numar) se creeaza odata cu linia; ParentLineNumber leaga componentele de linia parinte.
CREATE TABLE fa.AssetIntakeLine (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetIntakeLine PRIMARY KEY,
    AssetIntakeId          bigint            NOT NULL CONSTRAINT FK_AssetIntakeLine_Intake REFERENCES fa.AssetIntake(Id),
    LineNumber             smallint          NOT NULL,
    AssetId                bigint            NOT NULL CONSTRAINT FK_AssetIntakeLine_Asset REFERENCES fa.Asset(Id),
    ParentLineNumber       smallint          NULL,
    IntakeValue            decimal(19,4)     NOT NULL,
    NonDeductibleVat       decimal(19,4)     NOT NULL CONSTRAINT DF_AssetIntakeLine_NonDedVat DEFAULT (0),
    AdditionalCost         decimal(19,4)     NOT NULL CONSTRAINT DF_AssetIntakeLine_AdditionalCost DEFAULT (0),
    LocationId             int               NULL CONSTRAINT FK_AssetIntakeLine_Location REFERENCES core.Location(Id),
    ResponsibleEmployeeId  int               NULL CONSTRAINT FK_AssetIntakeLine_Employee REFERENCES core.Employee(Id),
    CostCenterId           int               NULL CONSTRAINT FK_AssetIntakeLine_CostCenter REFERENCES core.DimensionValue(Id),
    DepartmentId           int               NULL CONSTRAINT FK_AssetIntakeLine_Department REFERENCES core.DimensionValue(Id),
    SourceDocumentType     varchar(40)       NULL,
    SourceDocumentId       bigint            NULL,
    SourceLineId           bigint            NULL,
    RowVersion             rowversion        NOT NULL,
    CONSTRAINT CK_AssetIntakeLine_Values CHECK (IntakeValue >= 0 AND NonDeductibleVat >= 0 AND AdditionalCost >= 0),
    CONSTRAINT CK_AssetIntakeLine_Parent CHECK (ParentLineNumber IS NULL OR ParentLineNumber <> LineNumber),
    CONSTRAINT CK_AssetIntakeLine_Source CHECK ((SourceDocumentType IS NULL AND SourceDocumentId IS NULL) OR (SourceDocumentType IS NOT NULL AND SourceDocumentId IS NOT NULL))
);
CREATE UNIQUE INDEX UX_AssetIntakeLine_Intake_LineNumber ON fa.AssetIntakeLine (AssetIntakeId, LineNumber);
CREATE UNIQUE INDEX UX_AssetIntakeLine_Asset ON fa.AssetIntakeLine (AssetId);
CREATE INDEX IX_AssetIntakeLine_Location ON fa.AssetIntakeLine (LocationId) WHERE LocationId IS NOT NULL;
CREATE INDEX IX_AssetIntakeLine_Employee ON fa.AssetIntakeLine (ResponsibleEmployeeId) WHERE ResponsibleEmployeeId IS NOT NULL;
CREATE INDEX IX_AssetIntakeLine_CostCenter ON fa.AssetIntakeLine (CostCenterId) WHERE CostCenterId IS NOT NULL;
CREATE INDEX IX_AssetIntakeLine_Department ON fa.AssetIntakeLine (DepartmentId) WHERE DepartmentId IS NOT NULL;
CREATE INDEX IX_AssetIntakeLine_Source ON fa.AssetIntakeLine (SourceDocumentType, SourceLineId) WHERE SourceLineId IS NOT NULL;
GO
