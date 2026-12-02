-- Achizitii A1.2 (02.04, A1 3.4 si 3.5): conditiile comerciale ale furnizorului, catalogul furnizorului, regulile de potrivire pe denumire si
-- maparea UM-urilor furnizorului. Fara cheie straina raman coloanele spre nomenclatoare inca neimplementate in Nucleu (modalitate de plata,
-- Incoterm, mod de transport, natura tranzactiei, centre de cost, proiecte) si gestiunea (schema inv se creeaza dupa purch); le verifica
-- aplicatia cand nomenclatoarele apar. Codurile furnizorului se compara dupa SupplierCodeKey (SQL-24), denumirile dupa SupplierNameSearch
-- (normalizata de aplicatie: fara majuscule, diacritice si spatii multiple, SQL-25).

CREATE TABLE purch.SupplierTerms (
    Id                              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierTerms PRIMARY KEY,
    CompanyId                       int               NOT NULL CONSTRAINT FK_SupplierTerms_Company REFERENCES core.Company (Id),
    PartnerId                       int               NOT NULL CONSTRAINT FK_SupplierTerms_Partner REFERENCES core.Partner (Id),
    CurrencyCode                    char(3)           NOT NULL CONSTRAINT FK_SupplierTerms_Currency REFERENCES core.Currency (Code),
    PaymentTermDays                 smallint          NOT NULL CONSTRAINT DF_SupplierTerms_PaymentTermDays DEFAULT (30),
    PaymentMethodId                 int               NULL,
    LeadTimeDays                    smallint          NOT NULL CONSTRAINT DF_SupplierTerms_LeadTimeDays DEFAULT (7),
    MinOrderAmount                  decimal(19,4)     NULL,
    Incoterm                        char(3)           NULL,
    IncotermPlace                   nvarchar(100)     NULL,
    TransportModeCode               char(1)           NULL,
    TransactionNatureCode           varchar(3)        NULL,
    DefaultWarehouseId              int               NULL,
    BuyerUserId                     int               NULL CONSTRAINT FK_SupplierTerms_Buyer REFERENCES core.[User] (Id),
    DefaultOrderTransactionTypeId   int               NULL CONSTRAINT FK_SupplierTerms_OrderTransaction REFERENCES core.TransactionType (Id),
    DefaultReceiptTransactionTypeId int               NULL CONSTRAINT FK_SupplierTerms_ReceiptTransaction REFERENCES core.TransactionType (Id),
    DefaultInvoiceTransactionTypeId int               NULL CONSTRAINT FK_SupplierTerms_InvoiceTransaction REFERENCES core.TransactionType (Id),
    OrderChannel                    tinyint           NOT NULL CONSTRAINT DF_SupplierTerms_OrderChannel DEFAULT (1),
    OrderEmail                      nvarchar(200)     NULL,
    RequiresOrder                   tinyint           NULL,
    ReceiptTolerancePct             decimal(9,4)      NULL,
    ReceiptMinShelfLifePct          decimal(9,4)      NULL,
    IsBlocked                       bit               NOT NULL CONSTRAINT DF_SupplierTerms_IsBlocked DEFAULT (0),
    BlockReason                     nvarchar(300)     NULL,
    IsCritical                      bit               NOT NULL CONSTRAINT DF_SupplierTerms_IsCritical DEFAULT (0),
    Rating                          tinyint           NULL,
    Notes                           nvarchar(1000)    NULL,
    CreatedAt                       datetime2(3)      NOT NULL CONSTRAINT DF_SupplierTerms_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy                       int               NOT NULL,
    ModifiedAt                      datetime2(3)      NULL,
    ModifiedBy                      int               NULL,
    RowVersion                      rowversion        NOT NULL,
    CONSTRAINT UQ_SupplierTerms_Partner UNIQUE (CompanyId, PartnerId),
    CONSTRAINT CK_SupplierTerms_Days CHECK (PaymentTermDays BETWEEN 0 AND 730 AND LeadTimeDays BETWEEN 0 AND 730),
    CONSTRAINT CK_SupplierTerms_Amount CHECK (MinOrderAmount IS NULL OR MinOrderAmount >= 0),
    CONSTRAINT CK_SupplierTerms_OrderChannel CHECK (OrderChannel IN (1, 2, 3)),
    CONSTRAINT CK_SupplierTerms_RequiresOrder CHECK (RequiresOrder IS NULL OR RequiresOrder IN (0, 1, 2)),
    CONSTRAINT CK_SupplierTerms_Pct CHECK ((ReceiptTolerancePct IS NULL OR ReceiptTolerancePct BETWEEN 0 AND 100)
        AND (ReceiptMinShelfLifePct IS NULL OR ReceiptMinShelfLifePct BETWEEN 0 AND 100)),
    CONSTRAINT CK_SupplierTerms_Rating CHECK (Rating IS NULL OR Rating BETWEEN 1 AND 5),
    CONSTRAINT CK_SupplierTerms_Block CHECK (IsBlocked = 1 OR BlockReason IS NULL)
);
GO

-- Catalogul furnizorului (3.5). CompanyId NULL = valabil in toate firmele grupului.
CREATE TABLE purch.SupplierItem (
    Id                  int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierItem PRIMARY KEY,
    CompanyId           int               NULL CONSTRAINT FK_SupplierItem_Company REFERENCES core.Company (Id),
    CompanyKey          AS ISNULL(CompanyId, 0) PERSISTED,
    PartnerId           int               NOT NULL CONSTRAINT FK_SupplierItem_Partner REFERENCES core.Partner (Id),
    ItemVariantId       int               NOT NULL CONSTRAINT FK_SupplierItem_Variant REFERENCES core.ItemVariant (Id),
    SupplierCode        nvarchar(60)      NULL,
    SupplierCodeKey     AS UPPER(REPLACE(SupplierCode, N' ', N'')) PERSISTED,
    SupplierName        nvarchar(300)     NULL,
    SupplierNameSearch  nvarchar(300)     NULL,
    Gtin                varchar(14)       NULL,
    PurchaseUomId       int               NOT NULL CONSTRAINT FK_SupplierItem_Uom REFERENCES core.UnitOfMeasure (Id),
    MinOrderQty         decimal(19,6)     NULL,
    OrderMultiple       decimal(19,6)     NULL,
    LeadTimeDays        smallint          NULL,
    IsPreferred         bit               NOT NULL CONSTRAINT DF_SupplierItem_IsPreferred DEFAULT (0),
    CountryOfOriginCode char(2)           NULL,
    LastPrice           decimal(19,6)     NULL,
    LastPriceCurrency   char(3)           NULL,
    LastPurchaseDate    date              NULL,
    Source              tinyint           NOT NULL CONSTRAINT DF_SupplierItem_Source DEFAULT (1),
    IsActive            bit               NOT NULL CONSTRAINT DF_SupplierItem_IsActive DEFAULT (1),
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_SupplierItem_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int               NOT NULL,
    ModifiedAt          datetime2(3)      NULL,
    ModifiedBy          int               NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT CK_SupplierItem_Source CHECK (Source IN (1, 2, 3)),
    CONSTRAINT CK_SupplierItem_Identity CHECK (SupplierCode IS NOT NULL OR SupplierName IS NOT NULL OR Gtin IS NOT NULL),
    CONSTRAINT CK_SupplierItem_Qty CHECK ((MinOrderQty IS NULL OR MinOrderQty > 0) AND (OrderMultiple IS NULL OR OrderMultiple > 0)),
    CONSTRAINT CK_SupplierItem_LeadTime CHECK (LeadTimeDays IS NULL OR LeadTimeDays BETWEEN 0 AND 730)
);
GO
-- Acelasi cod al furnizorului, in acelasi UM, nu poate fi activ la doua variante (53001); verificarea completa (si intre „toate firmele” si o firma) e in procedura.
CREATE UNIQUE INDEX UX_SupplierItem_Code ON purch.SupplierItem (PartnerId, CompanyKey, SupplierCodeKey, PurchaseUomId)
    WHERE IsActive = 1 AND SupplierCode IS NOT NULL;
CREATE INDEX IX_SupplierItem_Variant ON purch.SupplierItem (ItemVariantId, CompanyId) INCLUDE (PartnerId, IsPreferred, IsActive);
CREATE INDEX IX_SupplierItem_Partner ON purch.SupplierItem (PartnerId, CompanyId) WHERE IsActive = 1;
GO

-- Reguli de potrivire pe denumire pentru liniile fara cod (3.5): tipar cu *, fara expresii regulate si fara SQL.
CREATE TABLE purch.SupplierItemMatchRule (
    Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierItemMatchRule PRIMARY KEY,
    CompanyId     int               NOT NULL CONSTRAINT FK_SupplierItemMatchRule_Company REFERENCES core.Company (Id),
    PartnerId     int               NOT NULL CONSTRAINT FK_SupplierItemMatchRule_Partner REFERENCES core.Partner (Id),
    Pattern       nvarchar(300)     NOT NULL,
    PatternSearch nvarchar(300)     NOT NULL,
    ItemVariantId int               NOT NULL CONSTRAINT FK_SupplierItemMatchRule_Variant REFERENCES core.ItemVariant (Id),
    Priority      int               NOT NULL CONSTRAINT DF_SupplierItemMatchRule_Priority DEFAULT (100),
    CostCenterId  int               NULL,
    ProjectId     int               NULL,
    IsActive      bit               NOT NULL CONSTRAINT DF_SupplierItemMatchRule_IsActive DEFAULT (1),
    CreatedAt     datetime2(3)      NOT NULL CONSTRAINT DF_SupplierItemMatchRule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy     int               NOT NULL,
    ModifiedAt    datetime2(3)      NULL,
    ModifiedBy    int               NULL,
    RowVersion    rowversion        NOT NULL,
    CONSTRAINT CK_SupplierItemMatchRule_Pattern CHECK (LEN(LTRIM(RTRIM(PatternSearch))) > 0 AND PatternSearch LIKE N'%[^*]%')
);
GO
CREATE INDEX IX_SupplierItemMatchRule_Partner ON purch.SupplierItemMatchRule (CompanyId, PartnerId, Priority) WHERE IsActive = 1;
GO

-- UM-ul trimis de furnizor (cod UN/ECE sau text) fata de UM-ul nostru; are prioritate fata de maparea generala din Nucleu (3.5).
CREATE TABLE purch.SupplierUomMap (
    Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierUomMap PRIMARY KEY,
    PartnerId       int               NOT NULL CONSTRAINT FK_SupplierUomMap_Partner REFERENCES core.Partner (Id),
    SupplierUomCode nvarchar(20)      NOT NULL,
    SupplierUomKey  AS UPPER(LTRIM(RTRIM(SupplierUomCode))) PERSISTED,
    ItemVariantId   int               NULL CONSTRAINT FK_SupplierUomMap_Variant REFERENCES core.ItemVariant (Id),
    VariantKey      AS ISNULL(ItemVariantId, 0) PERSISTED,
    UomId           int               NOT NULL CONSTRAINT FK_SupplierUomMap_Uom REFERENCES core.UnitOfMeasure (Id),
    CreatedAt       datetime2(3)      NOT NULL CONSTRAINT DF_SupplierUomMap_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy       int               NOT NULL,
    ModifiedAt      datetime2(3)      NULL,
    ModifiedBy      int               NULL,
    RowVersion      rowversion        NOT NULL,
    CONSTRAINT CK_SupplierUomMap_Code CHECK (LEN(LTRIM(RTRIM(SupplierUomCode))) > 0)
);
GO
CREATE UNIQUE INDEX UX_SupplierUomMap ON purch.SupplierUomMap (PartnerId, SupplierUomKey, VariantKey);
GO
