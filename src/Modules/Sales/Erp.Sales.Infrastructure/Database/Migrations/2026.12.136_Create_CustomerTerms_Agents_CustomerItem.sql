-- Vanzari V1.2 (02.03, V1 3.4–3.7 si 7): zonele, agentii si portofoliile, conditiile clientului in firma, punctele de livrare si catalogul clientului.
-- Gestiunile (DefaultWarehouseId) n-au cheie straina: sunt ale Stocurilor si se verifica la salvare, ca in setari. PriceListId (V2), ReturnPolicyId (V6)
-- si CommissionSchemeId (V7) primesc cheia straina in migrarile partilor lor. EmployeeId al agentului e doar valoare (SQL-16).
-- PaymentTermDays si PaymentMethodId pe client sunt NULL = valoarea grupei, apoi a firmei (precedenta din 3.4).

CREATE TABLE sales.SalesZone (
    Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesZone PRIMARY KEY,
    CompanyId     int               NOT NULL CONSTRAINT FK_SalesZone_Company REFERENCES core.Company (Id),
    Code          nvarchar(20)      NOT NULL,
    CodeKey       AS UPPER(Code) PERSISTED,
    Name          nvarchar(100)     NOT NULL,
    ParentZoneId  int               NULL CONSTRAINT FK_SalesZone_Parent REFERENCES sales.SalesZone (Id),
    CountyCode    nvarchar(3)       NULL CONSTRAINT FK_SalesZone_County REFERENCES core.County (Code),
    IsActive      bit               NOT NULL CONSTRAINT DF_SalesZone_IsActive DEFAULT (1),
    CreatedAt     datetime2(3)      NOT NULL CONSTRAINT DF_SalesZone_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy     int               NOT NULL,
    ModifiedAt    datetime2(3)      NULL,
    ModifiedBy    int               NULL,
    RowVersion    rowversion        NOT NULL,
    CONSTRAINT CK_SalesZone_Parent CHECK (ParentZoneId IS NULL OR ParentZoneId <> Id)
);
CREATE UNIQUE INDEX UX_SalesZone_Code ON sales.SalesZone (CompanyId, CodeKey);
CREATE INDEX IX_SalesZone_Parent ON sales.SalesZone (CompanyId, ParentZoneId);
GO

CREATE TABLE sales.SalesAgent (
    Id                  int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesAgent PRIMARY KEY,
    CompanyId           int               NOT NULL CONSTRAINT FK_SalesAgent_Company REFERENCES core.Company (Id),
    Code                nvarchar(20)      NOT NULL,
    CodeKey             AS UPPER(Code) PERSISTED,
    Name                nvarchar(150)     NOT NULL,
    UserId              int               NULL CONSTRAINT FK_SalesAgent_User REFERENCES core.[User] (Id),
    EmployeeId          int               NULL,
    PartnerId           int               NULL CONSTRAINT FK_SalesAgent_Partner REFERENCES core.Partner (Id),
    AgentKind           tinyint           NOT NULL,
    ManagerAgentId      int               NULL CONSTRAINT FK_SalesAgent_Manager REFERENCES sales.SalesAgent (Id),
    DefaultWarehouseId  int               NULL,
    MaxDiscountPct      decimal(9,4)      NULL,
    CommissionSchemeId  int               NULL,   -- cheie straina spre schema de comision, adaugata de migrarea V7
    ValidFrom           date              NOT NULL,
    ValidTo             date              NULL,
    IsActive            bit               NOT NULL CONSTRAINT DF_SalesAgent_IsActive DEFAULT (1),
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_SalesAgent_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int               NOT NULL,
    ModifiedAt          datetime2(3)      NULL,
    ModifiedBy          int               NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT CK_SalesAgent_Kind CHECK (AgentKind BETWEEN 1 AND 4),
    -- Agentii interni au utilizator; agentul extern comisionat are partenerul (V1 3.7).
    CONSTRAINT CK_SalesAgent_Identity CHECK ((AgentKind = 4 AND PartnerId IS NOT NULL) OR (AgentKind <> 4 AND UserId IS NOT NULL)),
    CONSTRAINT CK_SalesAgent_Manager CHECK (ManagerAgentId IS NULL OR ManagerAgentId <> Id),
    CONSTRAINT CK_SalesAgent_Discount CHECK (MaxDiscountPct IS NULL OR MaxDiscountPct BETWEEN 0 AND 100),
    CONSTRAINT CK_SalesAgent_Period CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom)
);
CREATE UNIQUE INDEX UX_SalesAgent_Code ON sales.SalesAgent (CompanyId, CodeKey);
CREATE UNIQUE INDEX UX_SalesAgent_User ON sales.SalesAgent (CompanyId, UserId) WHERE UserId IS NOT NULL;
CREATE INDEX IX_SalesAgent_Manager ON sales.SalesAgent (CompanyId, ManagerAgentId);
GO

CREATE TABLE sales.AgentPortfolio (
    Id                 int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AgentPortfolio PRIMARY KEY,
    CompanyId          int               NOT NULL CONSTRAINT FK_AgentPortfolio_Company REFERENCES core.Company (Id),
    AgentId            int               NOT NULL CONSTRAINT FK_AgentPortfolio_Agent REFERENCES sales.SalesAgent (Id),
    PartnerId          int               NULL CONSTRAINT FK_AgentPortfolio_Partner REFERENCES core.Partner (Id),
    SalesZoneId        int               NULL CONSTRAINT FK_AgentPortfolio_Zone REFERENCES sales.SalesZone (Id),
    CustomerGroupId    int               NULL CONSTRAINT FK_AgentPortfolio_Group REFERENCES sales.CustomerGroup (Id),
    IsPrimary          bit               NOT NULL CONSTRAINT DF_AgentPortfolio_IsPrimary DEFAULT (1),
    SubstituteAgentId  int               NULL CONSTRAINT FK_AgentPortfolio_Substitute REFERENCES sales.SalesAgent (Id),
    SubstituteFrom     date              NULL,
    SubstituteTo       date              NULL,
    ValidFrom          date              NOT NULL,
    ValidTo            date              NULL,
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_AgentPortfolio_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int               NOT NULL,
    ModifiedAt         datetime2(3)      NULL,
    ModifiedBy         int               NULL,
    RowVersion         rowversion        NOT NULL,
    CONSTRAINT CK_AgentPortfolio_Target CHECK ((CASE WHEN PartnerId IS NULL THEN 0 ELSE 1 END) + (CASE WHEN SalesZoneId IS NULL THEN 0 ELSE 1 END)
                                               + (CASE WHEN CustomerGroupId IS NULL THEN 0 ELSE 1 END) = 1),
    CONSTRAINT CK_AgentPortfolio_Period CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom),
    CONSTRAINT CK_AgentPortfolio_Substitute CHECK ((SubstituteAgentId IS NULL AND SubstituteFrom IS NULL AND SubstituteTo IS NULL)
        OR (SubstituteAgentId IS NOT NULL AND SubstituteAgentId <> AgentId AND SubstituteFrom IS NOT NULL AND SubstituteTo IS NOT NULL AND SubstituteTo >= SubstituteFrom))
);
-- Un singur principal deschis pe client, zona si grupa; suprapunerea perioadelor inchise se verifica in procedura (52010).
CREATE UNIQUE INDEX UX_AgentPortfolio_Partner ON sales.AgentPortfolio (CompanyId, PartnerId) WHERE IsPrimary = 1 AND ValidTo IS NULL AND PartnerId IS NOT NULL;
CREATE UNIQUE INDEX UX_AgentPortfolio_Zone ON sales.AgentPortfolio (CompanyId, SalesZoneId) WHERE IsPrimary = 1 AND ValidTo IS NULL AND SalesZoneId IS NOT NULL;
CREATE UNIQUE INDEX UX_AgentPortfolio_Group ON sales.AgentPortfolio (CompanyId, CustomerGroupId) WHERE IsPrimary = 1 AND ValidTo IS NULL AND CustomerGroupId IS NOT NULL;
CREATE INDEX IX_AgentPortfolio_Agent ON sales.AgentPortfolio (AgentId, ValidTo);
GO

CREATE TABLE sales.CustomerTerms (
    Id                               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CustomerTerms PRIMARY KEY,
    CompanyId                        int               NOT NULL CONSTRAINT FK_CustomerTerms_Company REFERENCES core.Company (Id),
    PartnerId                        int               NOT NULL CONSTRAINT FK_CustomerTerms_Partner REFERENCES core.Partner (Id),
    CustomerGroupId                  int               NOT NULL CONSTRAINT FK_CustomerTerms_CustomerGroup REFERENCES sales.CustomerGroup (Id),
    SalesChannelId                   int               NULL CONSTRAINT FK_CustomerTerms_SalesChannel REFERENCES sales.SalesChannel (Id),
    PriceListId                      int               NULL,   -- cheie straina spre lista de preturi, adaugata de migrarea V2
    CurrencyCode                     char(3)           NOT NULL CONSTRAINT FK_CustomerTerms_Currency REFERENCES core.Currency (Code),
    PaymentTermDays                  smallint          NULL,
    PaymentMethodId                  int               NULL CONSTRAINT FK_CustomerTerms_PaymentMethod REFERENCES core.PaymentMethod (Id),
    CreditLimitAmount                decimal(19,4)     NULL,
    CreditCheckMode                  tinyint           NULL,
    OverdueBlockDays                 smallint          NULL,
    CashOnly                         bit               NOT NULL CONSTRAINT DF_CustomerTerms_CashOnly DEFAULT (0),
    PayerPartnerId                   int               NULL CONSTRAINT FK_CustomerTerms_Payer REFERENCES core.Partner (Id),
    SalesAgentId                     int               NULL CONSTRAINT FK_CustomerTerms_SalesAgent REFERENCES sales.SalesAgent (Id),
    SalesZoneId                      int               NULL CONSTRAINT FK_CustomerTerms_SalesZone REFERENCES sales.SalesZone (Id),
    ShippingMethodId                 int               NULL CONSTRAINT FK_CustomerTerms_ShippingMethod REFERENCES sales.ShippingMethod (Id),
    DefaultWarehouseId               int               NULL,
    InvoiceGrouping                  tinyint           NOT NULL CONSTRAINT DF_CustomerTerms_InvoiceGrouping DEFAULT (1),
    RequiresCustomerOrderRef         bit               NOT NULL CONSTRAINT DF_CustomerTerms_ReqOrderRef DEFAULT (0),
    RequiresCustomerItemCodes        bit               NOT NULL CONSTRAINT DF_CustomerTerms_ReqItemCodes DEFAULT (0),
    PrintCustomerNames               bit               NOT NULL CONSTRAINT DF_CustomerTerms_PrintNames DEFAULT (0),
    PrintValuesOnDeliveryNote        bit               NOT NULL CONSTRAINT DF_CustomerTerms_PrintValues DEFAULT (1),
    AllowPartialDelivery             bit               NOT NULL CONSTRAINT DF_CustomerTerms_Partial DEFAULT (1),
    ReservationPriority              tinyint           NOT NULL CONSTRAINT DF_CustomerTerms_ReservationPriority DEFAULT (5),
    RequiredAdvancePct               decimal(9,4)      NULL,
    ConsignmentReportFrequency       tinyint           NULL,
    Incoterm                         char(3)           NULL CONSTRAINT FK_CustomerTerms_DeliveryTerm REFERENCES core.DeliveryTerm (Code),
    IncotermPlace                    nvarchar(100)     NULL,
    TransportModeCode                char(1)           NULL CONSTRAINT FK_CustomerTerms_TransportMode REFERENCES core.TransportMode (Code),
    TransactionNatureCode            varchar(3)        NULL CONSTRAINT FK_CustomerTerms_TransactionNature REFERENCES core.TransactionNature (Code),
    DefaultQuoteTransactionTypeId    int               NULL CONSTRAINT FK_CustomerTerms_TtQuote REFERENCES core.TransactionType (Id),
    DefaultOrderTransactionTypeId    int               NULL CONSTRAINT FK_CustomerTerms_TtOrder REFERENCES core.TransactionType (Id),
    DefaultDeliveryTransactionTypeId int               NULL CONSTRAINT FK_CustomerTerms_TtDelivery REFERENCES core.TransactionType (Id),
    DefaultInvoiceTransactionTypeId  int               NULL CONSTRAINT FK_CustomerTerms_TtInvoice REFERENCES core.TransactionType (Id),
    ReturnPolicyId                   int               NULL,   -- cheie straina spre politica de retur, adaugata de migrarea V6
    EmailOnValidation                bit               NULL,
    InvoiceEmail                     nvarchar(200)     NULL,
    IsBlocked                        bit               NOT NULL CONSTRAINT DF_CustomerTerms_IsBlocked DEFAULT (0),
    BlockReason                      nvarchar(300)     NULL,
    Notes                            nvarchar(1000)    NULL,
    CreatedAt                        datetime2(3)      NOT NULL CONSTRAINT DF_CustomerTerms_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy                        int               NOT NULL,
    ModifiedAt                       datetime2(3)      NULL,
    ModifiedBy                       int               NULL,
    RowVersion                       rowversion        NOT NULL,
    CONSTRAINT UQ_CustomerTerms_Partner UNIQUE (CompanyId, PartnerId),
    CONSTRAINT CK_CustomerTerms_Credit CHECK (ISNULL(CreditLimitAmount, 0) >= 0 AND ISNULL(OverdueBlockDays, 0) >= 0),
    CONSTRAINT CK_CustomerTerms_Term CHECK (PaymentTermDays IS NULL OR PaymentTermDays BETWEEN 0 AND 365),
    CONSTRAINT CK_CustomerTerms_Mode CHECK (CreditCheckMode IS NULL OR CreditCheckMode IN (0, 1, 2)),
    CONSTRAINT CK_CustomerTerms_Grouping CHECK (InvoiceGrouping BETWEEN 1 AND 5),
    CONSTRAINT CK_CustomerTerms_Priority CHECK (ReservationPriority BETWEEN 1 AND 9),
    CONSTRAINT CK_CustomerTerms_Advance CHECK (RequiredAdvancePct IS NULL OR RequiredAdvancePct BETWEEN 0 AND 100),
    CONSTRAINT CK_CustomerTerms_Consignment CHECK (ConsignmentReportFrequency IS NULL OR ConsignmentReportFrequency IN (1, 2)),
    CONSTRAINT CK_CustomerTerms_Payer CHECK (PayerPartnerId IS NULL OR PayerPartnerId <> PartnerId),
    CONSTRAINT CK_CustomerTerms_Block CHECK (IsBlocked = 0 OR BlockReason IS NOT NULL)
);
CREATE INDEX IX_CustomerTerms_Agent ON sales.CustomerTerms (CompanyId, SalesAgentId);
CREATE INDEX IX_CustomerTerms_Group ON sales.CustomerTerms (CompanyId, CustomerGroupId);
CREATE INDEX IX_CustomerTerms_Payer ON sales.CustomerTerms (CompanyId, PayerPartnerId) WHERE PayerPartnerId IS NOT NULL;
GO

CREATE TABLE sales.CustomerDeliveryPoint (
    Id                  int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CustomerDeliveryPoint PRIMARY KEY,
    CompanyId           int               NOT NULL CONSTRAINT FK_CustomerDeliveryPoint_Company REFERENCES core.Company (Id),
    PartnerId           int               NOT NULL CONSTRAINT FK_CustomerDeliveryPoint_Partner REFERENCES core.Partner (Id),
    PartnerAddressId    int               NOT NULL CONSTRAINT FK_CustomerDeliveryPoint_Address REFERENCES core.PartnerAddress (Id),
    Code                nvarchar(30)      NULL,
    SalesZoneId         int               NULL CONSTRAINT FK_CustomerDeliveryPoint_Zone REFERENCES sales.SalesZone (Id),
    DeliveryWindow      nvarchar(100)     NULL,
    DefaultWarehouseId  int               NULL,
    ShippingMethodId    int               NULL CONSTRAINT FK_CustomerDeliveryPoint_ShippingMethod REFERENCES sales.ShippingMethod (Id),
    ContactId           int               NULL CONSTRAINT FK_CustomerDeliveryPoint_Contact REFERENCES core.PartnerContact (Id),
    Instructions        nvarchar(500)     NULL,
    IsDefault           bit               NOT NULL CONSTRAINT DF_CustomerDeliveryPoint_IsDefault DEFAULT (0),
    IsActive            bit               NOT NULL CONSTRAINT DF_CustomerDeliveryPoint_IsActive DEFAULT (1),
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_CustomerDeliveryPoint_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int               NOT NULL,
    ModifiedAt          datetime2(3)      NULL,
    ModifiedBy          int               NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT CK_CustomerDeliveryPoint_Default CHECK (IsDefault = 0 OR IsActive = 1)
);
CREATE UNIQUE INDEX UX_CustomerDeliveryPoint_Address ON sales.CustomerDeliveryPoint (CompanyId, PartnerAddressId);
CREATE UNIQUE INDEX UX_CustomerDeliveryPoint_Default ON sales.CustomerDeliveryPoint (CompanyId, PartnerId) WHERE IsDefault = 1;
CREATE INDEX IX_CustomerDeliveryPoint_Partner ON sales.CustomerDeliveryPoint (CompanyId, PartnerId, IsActive);
GO

CREATE TABLE sales.CustomerItem (
    Id                  int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CustomerItem PRIMARY KEY,
    CompanyId           int               NULL CONSTRAINT FK_CustomerItem_Company REFERENCES core.Company (Id),
    CompanyKey          AS ISNULL(CompanyId, 0) PERSISTED,
    PartnerId           int               NOT NULL CONSTRAINT FK_CustomerItem_Partner REFERENCES core.Partner (Id),
    ItemVariantId       int               NOT NULL CONSTRAINT FK_CustomerItem_Variant REFERENCES core.ItemVariant (Id),
    CustomerCode        nvarchar(60)      NULL,
    CustomerCodeKey     AS UPPER(REPLACE(CustomerCode, N' ', N'')) PERSISTED,
    CustomerName        nvarchar(300)     NULL,
    CustomerNameSearch  nvarchar(300)     NULL,
    OrderUomId          int               NOT NULL CONSTRAINT FK_CustomerItem_Uom REFERENCES core.UnitOfMeasure (Id),
    OrderMultiple       decimal(19,6)     NULL,
    IsListed            bit               NOT NULL CONSTRAINT DF_CustomerItem_IsListed DEFAULT (0),
    ListedFrom          date              NULL,
    ListedTo            date              NULL,
    Source              tinyint           NOT NULL CONSTRAINT DF_CustomerItem_Source DEFAULT (1),
    IsActive            bit               NOT NULL CONSTRAINT DF_CustomerItem_IsActive DEFAULT (1),
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_CustomerItem_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int               NOT NULL,
    ModifiedAt          datetime2(3)      NULL,
    ModifiedBy          int               NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT CK_CustomerItem_Source CHECK (Source IN (1, 2, 3)),
    CONSTRAINT CK_CustomerItem_Identity CHECK (CustomerCode IS NOT NULL OR CustomerName IS NOT NULL OR IsListed = 1),
    CONSTRAINT CK_CustomerItem_Multiple CHECK (OrderMultiple IS NULL OR OrderMultiple > 0),
    CONSTRAINT CK_CustomerItem_Listed CHECK (ListedTo IS NULL OR ListedFrom IS NULL OR ListedTo >= ListedFrom)
);
-- Acelasi cod al clientului, in acelasi UM, nu e activ la doua variante (52002); verificarea intre „toate firmele” si o firma e in procedura.
CREATE UNIQUE INDEX UX_CustomerItem_Code ON sales.CustomerItem (PartnerId, CompanyKey, CustomerCodeKey, OrderUomId) WHERE CustomerCode IS NOT NULL AND IsActive = 1;
CREATE INDEX IX_CustomerItem_Variant ON sales.CustomerItem (ItemVariantId) INCLUDE (PartnerId, CustomerCode);
CREATE INDEX IX_CustomerItem_Name ON sales.CustomerItem (PartnerId, CustomerNameSearch);
CREATE INDEX IX_CustomerItem_Listed ON sales.CustomerItem (PartnerId, IsListed);
GO
