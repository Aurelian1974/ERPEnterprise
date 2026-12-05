-- Vanzari V7.1 (02.03, V7 3.2–3.8, 7): faptul de vanzare (un rand pe linia de factura sau de nota de credit, scris la validare), incasarile repartizate pe
-- randuri, istoricul corectiilor de cost, tintele lunare, schemele si extrasele de comision, nivelul de servire pe linia de comanda, jurnalul de exceptii
-- (doar adaugare) si setarile V7.

ALTER TABLE sales.SalesSettings ADD
    ServiceCompleteTolerancePct decimal(9,4) NOT NULL CONSTRAINT DF_SalesSettings_ServiceTolerance DEFAULT (0),
    ServiceOnTimeLateDays       tinyint      NOT NULL CONSTRAINT DF_SalesSettings_ServiceLate DEFAULT (0),
    CommissionCalcDay           tinyint      NOT NULL CONSTRAINT DF_SalesSettings_CommissionDay DEFAULT (3),
    InactiveCustomerDays        smallint     NOT NULL CONSTRAINT DF_SalesSettings_InactiveDays DEFAULT (60),
    DecliningCustomerPct        decimal(9,4) NOT NULL CONSTRAINT DF_SalesSettings_DecliningPct DEFAULT (20),
    ClassAPct                   decimal(9,4) NOT NULL CONSTRAINT DF_SalesSettings_ClassA DEFAULT (80),
    ClassBPct                   decimal(9,4) NOT NULL CONSTRAINT DF_SalesSettings_ClassB DEFAULT (95),
    CONSTRAINT CK_SalesSettings_V7 CHECK (ServiceCompleteTolerancePct BETWEEN 0 AND 100 AND CommissionCalcDay BETWEEN 1 AND 28 AND InactiveCustomerDays > 0
        AND DecliningCustomerPct BETWEEN 0 AND 100 AND ClassAPct > 0 AND ClassAPct < ClassBPct AND ClassBPct <= 100);
GO

-- Faptul de vanzare (V7 3.2). CostSource: 1 iesire din stoc · 2 retur · 3 cost configurat · 4 zero. Randul de ajustare de cost (AdjustmentOfLineId) are
-- valoarea neta zero si luna corectiei. ProvisionalCostRon: costul de la validare, pentru explicatia marjei.
CREATE TABLE sales.SalesFactLine (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesFactLine PRIMARY KEY,
    CompanyId          int           NOT NULL CONSTRAINT FK_SalesFactLine_Company REFERENCES core.Company (Id),
    InvoiceId          bigint        NOT NULL CONSTRAINT FK_SalesFactLine_Invoice REFERENCES sales.SalesInvoice (Id),
    InvoiceLineId      bigint        NOT NULL CONSTRAINT FK_SalesFactLine_InvoiceLine REFERENCES sales.SalesInvoiceLine (Id),
    AdjustmentOfLineId bigint        NULL     CONSTRAINT FK_SalesFactLine_AdjustmentOf REFERENCES sales.SalesFactLine (Id),
    IsReversal         bit           NOT NULL,
    CreditKind         tinyint       NULL,
    DocDate            date          NOT NULL,
    TaxPointDate       date          NULL,
    PeriodMonth        date          NOT NULL,
    PartnerId          int           NOT NULL CONSTRAINT FK_SalesFactLine_Partner REFERENCES core.Partner (Id),
    PayerPartnerId     int           NULL,
    DeliveryPointId    int           NULL,
    CustomerGroupId    int           NULL,
    SalesChannelId     int           NULL,
    SalesZoneId        int           NULL,
    AgentId            int           NULL     CONSTRAINT FK_SalesFactLine_Agent REFERENCES sales.SalesAgent (Id),
    ItemVariantId      int           NULL     CONSTRAINT FK_SalesFactLine_Variant REFERENCES core.ItemVariant (Id),
    ItemId             int           NULL,
    ItemGroupId        int           NULL,
    WarehouseId        int           NULL,
    QtyBase            decimal(19,6) NOT NULL,
    ListAmountRon      decimal(19,4) NOT NULL,
    DiscountAmountRon  decimal(19,4) NOT NULL,
    NetAmountRon       decimal(19,4) NOT NULL,
    CostAmountRon      decimal(19,4) NOT NULL,
    ProvisionalCostRon decimal(19,4) NOT NULL,
    CostSource         tinyint       NOT NULL,
    MarginAmountRon    AS (NetAmountRon - CostAmountRon) PERSISTED,
    IsFinal            bit           NOT NULL CONSTRAINT DF_SalesFactLine_IsFinal DEFAULT (0),
    FinalizedAt        datetime2(3)  NULL,
    CollectedAmountRon decimal(19,4) NOT NULL CONSTRAINT DF_SalesFactLine_Collected DEFAULT (0),
    CreatedAt          datetime2(3)  NOT NULL CONSTRAINT DF_SalesFactLine_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT CK_SalesFactLine_CostSource CHECK (CostSource BETWEEN 1 AND 4),
    CONSTRAINT CK_SalesFactLine_Period CHECK (DATEPART(DAY, PeriodMonth) = 1),
    CONSTRAINT CK_SalesFactLine_Adjustment CHECK (AdjustmentOfLineId IS NULL OR (NetAmountRon = 0 AND QtyBase = 0))
);
CREATE UNIQUE INDEX UX_SalesFactLine_InvoiceLine ON sales.SalesFactLine (InvoiceLineId) WHERE AdjustmentOfLineId IS NULL;
CREATE INDEX IX_SalesFactLine_Invoice ON sales.SalesFactLine (InvoiceId);
CREATE INDEX IX_SalesFactLine_Period ON sales.SalesFactLine (CompanyId, PeriodMonth) INCLUDE (AgentId, PartnerId, NetAmountRon, CostAmountRon);
CREATE NONCLUSTERED COLUMNSTORE INDEX NCCI_SalesFactLine ON sales.SalesFactLine (PeriodMonth, CompanyId, AgentId, PartnerId, ItemId, NetAmountRon, CostAmountRon);
GO

-- Corectiile de cost ale unui rand (V7 regula 3): fiecare CostStocAjustat aplicat, cu felul lui, pentru explicatia diferentei de marja. Unica pe eveniment.
CREATE TABLE sales.SalesFactCostChange (
    Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesFactCostChange PRIMARY KEY,
    FactLineId     bigint        NOT NULL CONSTRAINT FK_SalesFactCostChange_Line REFERENCES sales.SalesFactLine (Id),
    EventId        uniqueidentifier NOT NULL,
    AdjustmentKind tinyint       NOT NULL,
    AmountRon      decimal(19,4) NOT NULL,
    AccountingDate date          NOT NULL,
    CreatedAt      datetime2(3)  NOT NULL CONSTRAINT DF_SalesFactCostChange_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_SalesFactCostChange_Line ON sales.SalesFactCostChange (FactLineId);
CREATE INDEX IX_SalesFactCostChange_Event ON sales.SalesFactCostChange (EventId);
GO

-- Incasarile repartizate pe randuri (V7 3.2), din alocarile F3; desfacerea alocarii scrie randul cu semn schimbat.
CREATE TABLE sales.SalesFactCollection (
    Id           bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesFactCollection PRIMARY KEY,
    FactLineId   bigint        NOT NULL CONSTRAINT FK_SalesFactCollection_Line REFERENCES sales.SalesFactLine (Id),
    AllocationId bigint        NOT NULL,
    IsUndo       bit           NOT NULL,
    CollectedOn  date          NOT NULL,
    AmountRon    decimal(19,4) NOT NULL,
    CONSTRAINT UQ_SalesFactCollection UNIQUE (FactLineId, AllocationId, IsUndo)
);
CREATE INDEX IX_SalesFactCollection_Date ON sales.SalesFactCollection (CollectedOn) INCLUDE (FactLineId, AmountRon);
GO

-- Tintele lunare (V7 3.3). Dimension: 1 agent · 2 zona · 3 echipa (agentul sef) · 4 grupa de articole · 5 canal · 6 client.
-- Measure: 1 vanzare neta · 2 marja · 3 cantitate · 4 clienti activi.
CREATE TABLE sales.SalesTarget (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesTarget PRIMARY KEY,
    CompanyId   int           NOT NULL CONSTRAINT FK_SalesTarget_Company REFERENCES core.Company (Id),
    [Year]      smallint      NOT NULL,
    [Month]     tinyint       NOT NULL,
    Dimension   tinyint       NOT NULL,
    DimensionId int           NOT NULL,
    Measure     tinyint       NOT NULL,
    TargetValue decimal(19,4) NOT NULL,
    ReachedOn   date          NULL,
    CreatedAt   datetime2(3)  NOT NULL CONSTRAINT DF_SalesTarget_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy   int           NOT NULL,
    ModifiedAt  datetime2(3)  NULL,
    ModifiedBy  int           NULL,
    RowVersion  rowversion    NOT NULL,
    CONSTRAINT UQ_SalesTarget UNIQUE (CompanyId, [Year], [Month], Dimension, DimensionId, Measure),
    CONSTRAINT CK_SalesTarget CHECK ([Month] BETWEEN 1 AND 12 AND Dimension BETWEEN 1 AND 6 AND Measure BETWEEN 1 AND 4 AND TargetValue >= 0)
);
GO

-- Schemele de comision (V7 3.4). Basis: 1 marja incasata · 2 vanzarea neta incasata · 3 vanzarea neta facturata. TargetBonusBasis: 1 vanzare neta · 2 marja.
CREATE TABLE sales.CommissionScheme (
    Id                 int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CommissionScheme PRIMARY KEY,
    CompanyId          int           NOT NULL CONSTRAINT FK_CommissionScheme_Company REFERENCES core.Company (Id),
    Code               nvarchar(20)  NOT NULL,
    CodeKey            AS (UPPER(Code)) PERSISTED,
    Name               nvarchar(100) NOT NULL,
    Basis              tinyint       NOT NULL,
    RatePct            decimal(9,4)  NULL,
    TargetBonusPct     decimal(9,4)  NULL,
    TargetBonusBasis   tinyint       NULL,
    LateCollectionDays smallint      NOT NULL CONSTRAINT DF_CommissionScheme_Late DEFAULT (0),
    ValidFrom          date          NOT NULL,
    ValidTo            date          NULL,
    IsActive           bit           NOT NULL CONSTRAINT DF_CommissionScheme_Active DEFAULT (1),
    CreatedAt          datetime2(3)  NOT NULL CONSTRAINT DF_CommissionScheme_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy          int           NOT NULL,
    ModifiedAt         datetime2(3)  NULL,
    ModifiedBy         int           NULL,
    RowVersion         rowversion    NOT NULL,
    CONSTRAINT UQ_CommissionScheme_Code UNIQUE (CompanyId, CodeKey),
    CONSTRAINT CK_CommissionScheme CHECK (Basis BETWEEN 1 AND 3 AND (RatePct IS NULL OR RatePct BETWEEN 0 AND 100) AND LateCollectionDays >= 0
        AND (TargetBonusPct IS NULL OR (TargetBonusPct BETWEEN 0 AND 100 AND TargetBonusBasis IN (1, 2))) AND (ValidTo IS NULL OR ValidTo >= ValidFrom))
);
-- Pragurile pe realizarea tintei: de la FromAchievementPct in sus, procentul RatePct.
CREATE TABLE sales.CommissionTier (
    Id                 int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CommissionTier PRIMARY KEY,
    SchemeId           int          NOT NULL CONSTRAINT FK_CommissionTier_Scheme REFERENCES sales.CommissionScheme (Id) ON DELETE CASCADE,
    FromAchievementPct decimal(9,4) NOT NULL,
    RatePct            decimal(9,4) NOT NULL,
    CONSTRAINT UQ_CommissionTier UNIQUE (SchemeId, FromAchievementPct),
    CONSTRAINT CK_CommissionTier CHECK (FromAchievementPct >= 0 AND RatePct BETWEEN 0 AND 100)
);
CREATE TABLE sales.CommissionSchemeExcludedGroup (
    SchemeId    int NOT NULL CONSTRAINT FK_CommissionExcluded_Scheme REFERENCES sales.CommissionScheme (Id) ON DELETE CASCADE,
    ItemGroupId int NOT NULL,
    CONSTRAINT PK_CommissionSchemeExcludedGroup PRIMARY KEY (SchemeId, ItemGroupId)
);
ALTER TABLE sales.SalesAgent ADD CONSTRAINT FK_SalesAgent_CommissionScheme FOREIGN KEY (CommissionSchemeId) REFERENCES sales.CommissionScheme (Id);
CREATE INDEX IX_SalesAgent_CommissionScheme ON sales.SalesAgent (CommissionSchemeId) WHERE CommissionSchemeId IS NOT NULL;
GO

-- Extrasul lunar de comision (V7 3.4, seria CMS). Status: 1 Calculat · 2 Aprobat · 3 Exportat · 9 Anulat.
CREATE TABLE sales.CommissionStatement (
    Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_CommissionStatement PRIMARY KEY,
    CompanyId      int           NOT NULL CONSTRAINT FK_CommissionStatement_Company REFERENCES core.Company (Id),
    Number         nvarchar(30)  NOT NULL,
    AgentId        int           NOT NULL CONSTRAINT FK_CommissionStatement_Agent REFERENCES sales.SalesAgent (Id),
    [Year]         smallint      NOT NULL,
    [Month]        tinyint       NOT NULL,
    SchemeId       int           NOT NULL CONSTRAINT FK_CommissionStatement_Scheme REFERENCES sales.CommissionScheme (Id),
    RatePct        decimal(9,4)  NOT NULL,
    AchievementPct decimal(9,4)  NULL,
    BaseAmountRon  decimal(19,4) NOT NULL,
    CommissionRon  decimal(19,2) NOT NULL,
    BonusRon       decimal(19,2) NOT NULL,
    AdjustmentRon  decimal(19,2) NOT NULL CONSTRAINT DF_CommissionStatement_Adjustment DEFAULT (0),
    TotalRon       AS (CommissionRon + BonusRon + AdjustmentRon) PERSISTED,
    [Status]       tinyint       NOT NULL CONSTRAINT DF_CommissionStatement_Status DEFAULT (1),
    CalculatedAt   datetime2(3)  NOT NULL CONSTRAINT DF_CommissionStatement_CalculatedAt DEFAULT (SYSUTCDATETIME()),
    CalculatedBy   int           NOT NULL,
    ApprovedAt     datetime2(3)  NULL,
    ApprovedBy     int           NULL,
    ExportedAt     datetime2(3)  NULL,
    RowVersion     rowversion    NOT NULL,
    CONSTRAINT CK_CommissionStatement CHECK ([Month] BETWEEN 1 AND 12 AND [Status] IN (1, 2, 3, 9))
);
CREATE UNIQUE INDEX UX_CommissionStatement_Agent ON sales.CommissionStatement (AgentId, [Year], [Month]) WHERE [Status] <> 9;
CREATE INDEX IX_CommissionStatement_Status ON sales.CommissionStatement (CompanyId, [Status]);
CREATE UNIQUE INDEX UX_CommissionStatement_Number ON sales.CommissionStatement (CompanyId, Number);

CREATE TABLE sales.CommissionStatementLine (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_CommissionStatementLine PRIMARY KEY,
    StatementId      bigint        NOT NULL CONSTRAINT FK_CommissionStatementLine_Statement REFERENCES sales.CommissionStatement (Id),
    InvoiceId        bigint        NOT NULL CONSTRAINT FK_CommissionStatementLine_Invoice REFERENCES sales.SalesInvoice (Id),
    NetAmountRon     decimal(19,4) NOT NULL,
    MarginAmountRon  decimal(19,4) NOT NULL,
    CollectedRon     decimal(19,4) NOT NULL,
    BaseAmountRon    decimal(19,4) NOT NULL,
    CommissionRon    decimal(19,4) NOT NULL
);
CREATE INDEX IX_CommissionStatementLine_Statement ON sales.CommissionStatementLine (StatementId);
GO

-- Nivelul de servire pe linia de comanda confirmata (V7 3.5), recalculat din comenzi si avize (sales.usp_Service_Update).
CREATE TABLE sales.OrderLineService (
    OrderLineId      bigint        NOT NULL CONSTRAINT PK_OrderLineService PRIMARY KEY CONSTRAINT FK_OrderLineService_Line REFERENCES sales.SalesOrderLine (Id),
    CompanyId        int           NOT NULL,
    SalesOrderId     bigint        NOT NULL,
    PartnerId        int           NOT NULL,
    AgentId          int           NULL,
    ItemVariantId    int           NOT NULL,
    WarehouseId      int           NULL,
    RequestedDate    date          NULL,
    PromisedDate     date          NOT NULL,
    ConfirmedQty     decimal(19,6) NOT NULL,
    DeliveredQty     decimal(19,6) NOT NULL,
    LastDeliveryDate date          NULL,
    IsOnTime         bit           NOT NULL,
    IsComplete       bit           NOT NULL,
    LostQty          decimal(19,6) NOT NULL,
    LostReasonId     int           NULL CONSTRAINT FK_OrderLineService_Reason REFERENCES sales.ReasonCode (Id),
    LostAmountRon    decimal(19,4) NOT NULL,
    UpdatedAt        datetime2(3)  NOT NULL CONSTRAINT DF_OrderLineService_UpdatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_OrderLineService_Promised ON sales.OrderLineService (CompanyId, PromisedDate);
GO

-- Jurnalul de exceptii (V7 3.7): doar adaugare (SP-18).
CREATE TABLE sales.ExceptionLog (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesExceptionLog PRIMARY KEY,
    CompanyId     int            NOT NULL CONSTRAINT FK_SalesExceptionLog_Company REFERENCES core.Company (Id),
    OccurredAt    datetime2(3)   NOT NULL CONSTRAINT DF_SalesExceptionLog_OccurredAt DEFAULT (SYSUTCDATETIME()),
    ExceptionCode varchar(40)    NOT NULL,
    DocType       varchar(40)    NOT NULL,
    DocId         bigint         NOT NULL,
    DocLineId     bigint         NULL,
    PartnerId     int            NULL CONSTRAINT FK_SalesExceptionLog_Partner REFERENCES core.Partner (Id),
    AgentId       int            NULL,
    AmountRon     decimal(19,4)  NULL,
    Details       nvarchar(2000) NULL,
    RequestedBy   int            NOT NULL CONSTRAINT FK_SalesExceptionLog_Requested REFERENCES core.[User] (Id),
    ApprovedBy    int            NOT NULL CONSTRAINT FK_SalesExceptionLog_Approved REFERENCES core.[User] (Id),
    Reason        nvarchar(500)  NOT NULL,
    CONSTRAINT CK_SalesExceptionLog_Details CHECK (Details IS NULL OR ISJSON(Details) = 1)
);
CREATE INDEX IX_SalesExceptionLog_Occurred ON sales.ExceptionLog (CompanyId, OccurredAt);
CREATE INDEX IX_SalesExceptionLog_Document ON sales.ExceptionLog (DocType, DocId);
GO

CREATE TRIGGER sales.TR_ExceptionLog_Immutable ON sales.ExceptionLog
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 52803, N'Jurnalul de excepții nu se modifică și nu se șterge.', 1;
END;
GO

-- Costul unui rand definitiv nu se mai schimba (V7 regula 3): corectia intra ca rand de ajustare.
CREATE TRIGGER sales.TR_SalesFactLine_FinalCost ON sales.SalesFactLine
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted AS i JOIN deleted AS d ON d.Id = i.Id WHERE d.IsFinal = 1 AND (i.CostAmountRon <> d.CostAmountRon OR i.IsFinal = 0))
        THROW 52801, N'Marja lunii este definitivă; corecția de cost intră ca rând de ajustare.', 1;
END;
GO
