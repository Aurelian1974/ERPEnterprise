-- Vanzari V4.2 (02.03, V4 3.1, 3.4, 3.7–3.11, 7): dispozitia de livrare (DL-CV) cu loturile pregatite, planul de livrare cu vehiculele, regulile si
-- declaratiile e-Transport, confirmarea livrarii si refuzul (stornarea in ciorna), consignatia (AV-CSG si raportul de consum) si setarile V4.
-- Gestiunile, loturile si utilizatorii sunt ai altor module: fara chei straine spre ele (se verifica prin IWarehouseLookup si IStockLedger).
-- Cantitatile sunt in UM de baza (ca restul DELIVER si PREPARE).

ALTER TABLE sales.SalesSettings ADD
    PickingDocument       tinyint NOT NULL CONSTRAINT DF_SalesSettings_PickingDocument DEFAULT (1),
    ShortPickAction       tinyint NOT NULL CONSTRAINT DF_SalesSettings_ShortPickAction DEFAULT (1),
    TrackDispatchAndPod   bit     NOT NULL CONSTRAINT DF_SalesSettings_TrackDispatchAndPod DEFAULT (1),
    PodRequiredForInvoice bit     NOT NULL CONSTRAINT DF_SalesSettings_PodRequiredForInvoice DEFAULT (0),
    ETransportCheck       tinyint NOT NULL CONSTRAINT DF_SalesSettings_ETransportCheck DEFAULT (2),
    ETransportRequestAt   tinyint NOT NULL CONSTRAINT DF_SalesSettings_ETransportRequestAt DEFAULT (1);
GO
ALTER TABLE sales.SalesSettings ADD CONSTRAINT CK_SalesSettings_Delivery CHECK (PickingDocument IN (1, 2) AND ShortPickAction IN (1, 2)
    AND ETransportCheck IN (1, 2) AND ETransportRequestAt IN (1, 2));
GO

-- Vehiculul firmei (V4 3.4): numarul de inmatriculare cautat fara spatii, liniute si diferente de litere (PlateNoKey, V4-A13).
CREATE TABLE sales.Vehicle (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Vehicle PRIMARY KEY,
    CompanyId        int            NOT NULL CONSTRAINT FK_Vehicle_Company REFERENCES core.Company (Id),
    PlateNo          nvarchar(15)   NOT NULL,
    PlateNoKey       AS UPPER(REPLACE(REPLACE(PlateNo, N' ', N''), N'-', N'')) PERSISTED,
    Name             nvarchar(100)  NULL,
    CapacityKg       decimal(19,3)  NULL,
    CapacityM3       decimal(19,3)  NULL,
    DefaultTrailerNo nvarchar(15)   NULL,
    StrictCapacity   bit            NOT NULL CONSTRAINT DF_Vehicle_Strict DEFAULT (0),
    IsActive         bit            NOT NULL CONSTRAINT DF_Vehicle_IsActive DEFAULT (1),
    CreatedAt        datetime2(3)   NOT NULL CONSTRAINT DF_Vehicle_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy        int            NOT NULL,
    ModifiedAt       datetime2(3)   NULL,
    ModifiedBy       int            NULL,
    RowVersion       rowversion     NOT NULL,
    CONSTRAINT CK_Vehicle_Capacity CHECK ((CapacityKg IS NULL OR CapacityKg > 0) AND (CapacityM3 IS NULL OR CapacityM3 > 0))
);
CREATE UNIQUE INDEX UX_Vehicle_Plate ON sales.Vehicle (CompanyId, PlateNoKey);
GO

-- Planul de livrare (V4 3.4). Status: 1 Planificat · 3 Incarcat · 6 Plecat · 4 Incheiat.
CREATE TABLE sales.DeliveryPlan (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DeliveryPlan PRIMARY KEY,
    CompanyId          int            NOT NULL CONSTRAINT FK_DeliveryPlan_Company REFERENCES core.Company (Id),
    Number             nvarchar(30)   NOT NULL,
    PlanDate           date           NOT NULL,
    WarehouseId        int            NOT NULL,
    VehicleId          int            NULL     CONSTRAINT FK_DeliveryPlan_Vehicle REFERENCES sales.Vehicle (Id),
    DriverUserId       int            NULL,
    DriverName         nvarchar(100)  NULL,
    CarrierPartnerId   int            NULL     CONSTRAINT FK_DeliveryPlan_Carrier REFERENCES core.Partner (Id),
    TrailerNo          nvarchar(15)   NULL,
    [Status]           tinyint        NOT NULL CONSTRAINT DF_DeliveryPlan_Status DEFAULT (1),
    TotalGrossWeightKg decimal(19,3)  NOT NULL CONSTRAINT DF_DeliveryPlan_Kg DEFAULT (0),
    TotalValueRon      decimal(19,4)  NOT NULL CONSTRAINT DF_DeliveryPlan_Value DEFAULT (0),
    Note               nvarchar(500)  NULL,
    DispatchedAt       datetime2(3)   NULL,
    CompletedAt        datetime2(3)   NULL,
    CreatedAt          datetime2(3)   NOT NULL CONSTRAINT DF_DeliveryPlan_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int            NOT NULL,
    ModifiedAt         datetime2(3)   NULL,
    ModifiedBy         int            NULL,
    RowVersion         rowversion     NOT NULL,
    CONSTRAINT CK_DeliveryPlan_Status CHECK ([Status] IN (1, 3, 4, 6))
);
CREATE UNIQUE INDEX UX_DeliveryPlan_Number ON sales.DeliveryPlan (CompanyId, Number);
CREATE INDEX IX_DeliveryPlan_Date ON sales.DeliveryPlan (CompanyId, PlanDate, WarehouseId);
CREATE INDEX IX_DeliveryPlan_Vehicle ON sales.DeliveryPlan (VehicleId, PlanDate) WHERE VehicleId IS NOT NULL;
GO

-- Oprirea: clientul si punctul de livrare, in ordinea traseului; avizele opririi au DeliveryPlanStopId.
CREATE TABLE sales.DeliveryPlanStop (
    Id              bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DeliveryPlanStop PRIMARY KEY,
    PlanId          bigint         NOT NULL CONSTRAINT FK_DeliveryPlanStop_Plan REFERENCES sales.DeliveryPlan (Id),
    Seq             smallint       NOT NULL,
    PartnerId       int            NOT NULL CONSTRAINT FK_DeliveryPlanStop_Partner REFERENCES core.Partner (Id),
    DeliveryPointId int            NULL     CONSTRAINT FK_DeliveryPlanStop_Point REFERENCES sales.CustomerDeliveryPoint (Id),
    ArrivedAt       datetime2(0)   NULL,
    DeliveredAt     datetime2(0)   NULL,
    CONSTRAINT UQ_DeliveryPlanStop UNIQUE (PlanId, Seq)
);
GO

-- Dispozitia de livrare (V4 3.1). Status: 1 Ciorna · 3 Lansata · 5 In pregatire · 6 Pregatita · 4 Inchisa · 9 Anulata.
CREATE TABLE sales.DeliveryOrder (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DeliveryOrder PRIMARY KEY,
    CompanyId         int            NOT NULL CONSTRAINT FK_DeliveryOrder_Company REFERENCES core.Company (Id),
    TransactionTypeId int            NOT NULL CONSTRAINT FK_DeliveryOrder_Tt REFERENCES core.TransactionType (Id),
    Number            nvarchar(30)   NOT NULL,
    DocDate           date           NOT NULL,
    WarehouseId       int            NOT NULL,
    DepotId           int            NULL,
    PlannedDate       date           NOT NULL,
    DeliveryPlanId    bigint         NULL     CONSTRAINT FK_DeliveryOrder_Plan REFERENCES sales.DeliveryPlan (Id),
    AssignedToUserId  int            NULL,
    Priority          tinyint        NOT NULL CONSTRAINT DF_DeliveryOrder_Priority DEFAULT (5),
    [Status]          tinyint        NOT NULL CONSTRAINT DF_DeliveryOrder_Status DEFAULT (1),
    PackagesCount     smallint       NULL,
    PalletsCount      smallint       NULL,
    GrossWeightKg     decimal(19,3)  NOT NULL CONSTRAINT DF_DeliveryOrder_Kg DEFAULT (0),
    VolumeM3          decimal(19,3)  NULL,
    NoteToWarehouse   nvarchar(1000) NULL,
    NeedsRework       bit            NOT NULL CONSTRAINT DF_DeliveryOrder_Rework DEFAULT (0),
    OrderChanged      bit            NOT NULL CONSTRAINT DF_DeliveryOrder_OrderChanged DEFAULT (0),
    ReleasedAt        datetime2(3)   NULL,
    ReleasedBy        int            NULL,
    CompletedAt       datetime2(3)   NULL,
    CreatedAt         datetime2(3)   NOT NULL CONSTRAINT DF_DeliveryOrder_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int            NOT NULL,
    ModifiedAt        datetime2(3)   NULL,
    ModifiedBy        int            NULL,
    RowVersion        rowversion     NOT NULL,
    CONSTRAINT CK_DeliveryOrder_Status CHECK ([Status] IN (1, 3, 4, 5, 6, 9)),
    CONSTRAINT CK_DeliveryOrder_Priority CHECK (Priority BETWEEN 1 AND 9)
);
CREATE UNIQUE INDEX UX_DeliveryOrder_Number ON sales.DeliveryOrder (CompanyId, Number);
CREATE INDEX IX_DeliveryOrder_Status ON sales.DeliveryOrder (CompanyId, WarehouseId, [Status], PlannedDate);
GO

-- Linia: o linie de comanda, cantitatea ceruta (restul PREPARE) si cea pregatita (suma alegerilor), cu motivul diferentei (tip 8).
CREATE TABLE sales.DeliveryOrderLine (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DeliveryOrderLine PRIMARY KEY,
    DeliveryOrderId    bigint         NOT NULL CONSTRAINT FK_DOL_Order REFERENCES sales.DeliveryOrder (Id),
    [LineNo]           smallint       NOT NULL,
    SalesOrderLineId   bigint         NOT NULL CONSTRAINT FK_DOL_SalesOrderLine REFERENCES sales.SalesOrderLine (Id),
    PartnerId          int            NOT NULL CONSTRAINT FK_DOL_Partner REFERENCES core.Partner (Id),
    DeliveryPointId    int            NULL     CONSTRAINT FK_DOL_Point REFERENCES sales.CustomerDeliveryPoint (Id),
    ItemVariantId      int            NOT NULL CONSTRAINT FK_DOL_Variant REFERENCES core.ItemVariant (Id),
    QtyRequested       decimal(19,6)  NOT NULL,
    QtyPicked          decimal(19,6)  NOT NULL CONSTRAINT DF_DOL_Picked DEFAULT (0),
    DifferenceReasonId int            NULL     CONSTRAINT FK_DOL_Reason REFERENCES sales.ReasonCode (Id),
    MinShelfLifeDays   smallint       NULL,
    GrossWeightKg      decimal(19,3)  NOT NULL CONSTRAINT DF_DOL_Kg DEFAULT (0),
    CONSTRAINT UQ_DOL UNIQUE (DeliveryOrderId, [LineNo]),
    CONSTRAINT CK_DOL_Qty CHECK (QtyRequested > 0 AND QtyPicked >= 0 AND QtyPicked <= QtyRequested)
);
CREATE INDEX IX_DOL_SalesOrderLine ON sales.DeliveryOrderLine (SalesOrderLineId) INCLUDE (DeliveryOrderId, QtyRequested, QtyPicked);
GO

-- Alegerea: lotul propus la lansare (S4) si cantitatea pregatita; rezervarea specifica pe lot are in Stocuri cheia liniei -Id (S5).
CREATE TABLE sales.DeliveryOrderPick (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DeliveryOrderPick PRIMARY KEY,
    LineId            bigint         NOT NULL CONSTRAINT FK_DOP_Line REFERENCES sales.DeliveryOrderLine (Id),
    LotId             int            NULL,
    SerialId          int            NULL,
    LotCode           nvarchar(50)   NULL,
    ExpiryDate        date           NULL,
    QtyProposed       decimal(19,6)  NOT NULL CONSTRAINT DF_DOP_Proposed DEFAULT (0),
    QtyPicked         decimal(19,6)  NULL,
    LotOverrideReason tinyint        NULL,
    PickedBy          int            NULL,
    PickedAt          datetime2(3)   NULL,
    CONSTRAINT CK_DOP_Qty CHECK (QtyProposed >= 0 AND (QtyPicked IS NULL OR QtyPicked >= 0)),
    CONSTRAINT CK_DOP_Override CHECK (LotOverrideReason IS NULL OR LotOverrideReason IN (1, 2, 3))
);
CREATE INDEX IX_DOP_Line ON sales.DeliveryOrderPick (LineId);
GO

-- Avizul: dispozitia, planul si oprirea, gestiunea de consignatie, confirmarea livrarii; stornarea poate fi si ciorna (refuzul, V4 3.8).
ALTER TABLE sales.SalesDeliveryNote DROP CONSTRAINT CK_SDN_Reversal;
GO
ALTER TABLE sales.SalesDeliveryNote ADD
    DeliveryOrderId        bigint         NULL CONSTRAINT FK_SDN_DeliveryOrder REFERENCES sales.DeliveryOrder (Id),
    ConsignmentWarehouseId int            NULL,
    DeliveryPlanId         bigint         NULL CONSTRAINT FK_SDN_Plan REFERENCES sales.DeliveryPlan (Id),
    DeliveryPlanStopId     bigint         NULL CONSTRAINT FK_SDN_PlanStop REFERENCES sales.DeliveryPlanStop (Id),
    DeliveredAt            datetime2(0)   NULL,
    ReceivedByName         nvarchar(100)  NULL,
    PodAttachmentId        int            NULL CONSTRAINT FK_SDN_Pod REFERENCES core.Attachment (Id),
    ConfirmedAt            datetime2(3)   NULL,
    ConfirmedBy            int            NULL;
GO
ALTER TABLE sales.SalesDeliveryNote ADD
    CONSTRAINT CK_SDN_Reversal CHECK ((IsReversal = 0 AND ReversalOfId IS NULL) OR (IsReversal = 1 AND ReversalOfId IS NOT NULL AND [Status] IN (1, 3))),
    CONSTRAINT CK_SDN_Consignment CHECK (ConsignmentWarehouseId IS NULL OR ConsignmentWarehouseId <> WarehouseId);
CREATE INDEX IX_SDN_DeliveryOrder ON sales.SalesDeliveryNote (DeliveryOrderId) WHERE DeliveryOrderId IS NOT NULL;
CREATE INDEX IX_SDN_Plan ON sales.SalesDeliveryNote (DeliveryPlanId) WHERE DeliveryPlanId IS NOT NULL;
GO

ALTER TABLE sales.SalesDeliveryNoteLine ADD
    DeliveryOrderLineId       bigint        NULL CONSTRAINT FK_SDNL_DeliveryOrderLine REFERENCES sales.DeliveryOrderLine (Id),
    ReceivedQtyBase           decimal(19,6) NULL,
    ReceiveDifferenceReasonId int           NULL CONSTRAINT FK_SDNL_ReceiveReason REFERENCES sales.ReasonCode (Id);
GO
CREATE INDEX IX_SDNL_DeliveryOrderLine ON sales.SalesDeliveryNoteLine (DeliveryOrderLineId) INCLUDE (DeliveryNoteId, QtyBase) WHERE DeliveryOrderLineId IS NOT NULL;
GO

ALTER TABLE sales.SalesDeliveryNoteLot ADD
    DeliveryOrderPickId bigint NULL CONSTRAINT FK_SDNLot_Pick REFERENCES sales.DeliveryOrderPick (Id);
GO
CREATE INDEX IX_SDNLot_Pick ON sales.SalesDeliveryNoteLot (DeliveryOrderPickId) WHERE DeliveryOrderPickId IS NOT NULL;
GO

-- Regulile e-Transport (V4 3.7): CompanyId gol = regula livrata (IsSystem), comuna firmelor; firma isi adauga reguli proprii.
-- Scope: 1 national · 2 intracomunitar · 3 import / export. ThresholdBasis: 1 incarcatura vehiculului pe cursa · 2 documentul.
-- CnCodePrefixes: prefixele codurilor NC, despartite prin virgula (gol = toate bunurile).
CREATE TABLE sales.ETransportRule (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ETransportRule PRIMARY KEY,
    CompanyId        int            NULL     CONSTRAINT FK_ETransportRule_Company REFERENCES core.Company (Id),
    Code             nvarchar(20)   NOT NULL,
    CodeKey          AS UPPER(Code) PERSISTED,
    Name             nvarchar(150)  NOT NULL,
    Scope            tinyint        NOT NULL,
    CnCodePrefixes   nvarchar(max)  NULL,
    MinGrossWeightKg decimal(19,3)  NOT NULL CONSTRAINT DF_ETransportRule_Kg DEFAULT (0),
    MinValueRon      decimal(19,4)  NOT NULL CONSTRAINT DF_ETransportRule_Value DEFAULT (0),
    ThresholdBasis   tinyint        NOT NULL CONSTRAINT DF_ETransportRule_Basis DEFAULT (1),
    ValidFrom        date           NOT NULL,
    ValidTo          date           NULL,
    IsActive         bit            NOT NULL CONSTRAINT DF_ETransportRule_IsActive DEFAULT (1),
    IsSystem         bit            NOT NULL CONSTRAINT DF_ETransportRule_IsSystem DEFAULT (0),
    CreatedAt        datetime2(3)   NOT NULL CONSTRAINT DF_ETransportRule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy        int            NOT NULL,
    ModifiedAt       datetime2(3)   NULL,
    ModifiedBy       int            NULL,
    RowVersion       rowversion     NOT NULL,
    CONSTRAINT CK_ETransportRule_Values CHECK (MinGrossWeightKg >= 0 AND MinValueRon >= 0 AND Scope IN (1, 2, 3) AND ThresholdBasis IN (1, 2)
        AND (ValidTo IS NULL OR ValidTo >= ValidFrom))
);
CREATE UNIQUE INDEX UX_ETransportRule_Code ON sales.ETransportRule (CompanyId, CodeKey);
CREATE INDEX IX_ETransportRule_Scope ON sales.ETransportRule (Scope, IsActive);
GO

-- Declaratia e-Transport a avizului (V4 3.7). Status: 1 Necesara · 2 Ceruta · 3 Obtinuta · 4 Respinsa · 5 Anulata · 6 Inchisa.
CREATE TABLE sales.ETransportDeclaration (
    Id                bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ETransportDeclaration PRIMARY KEY,
    CompanyId         int            NOT NULL CONSTRAINT FK_ETD_Company REFERENCES core.Company (Id),
    DeliveryNoteId    bigint         NOT NULL CONSTRAINT FK_ETD_Note REFERENCES sales.SalesDeliveryNote (Id),
    Seq               smallint       NOT NULL,
    RuleId            int            NULL     CONSTRAINT FK_ETD_Rule REFERENCES sales.ETransportRule (Id),
    OperationTypeCode varchar(3)     NOT NULL CONSTRAINT FK_ETD_Operation REFERENCES core.ETransportOperationType (Code),
    PurposeCode       varchar(4)     NOT NULL,
    [Status]          tinyint        NOT NULL CONSTRAINT DF_ETD_Status DEFAULT (1),
    RequestId         uniqueidentifier NULL,
    Uit               varchar(20)    NULL,
    UitValidUntil     date           NULL,
    Errors            nvarchar(2000) NULL,
    VehicleNo         nvarchar(15)   NULL,
    TrailerNo         nvarchar(15)   NULL,
    TransportDate     date           NOT NULL,
    GrossWeightKg     decimal(19,3)  NOT NULL CONSTRAINT DF_ETD_Kg DEFAULT (0),
    ValueRon          decimal(19,4)  NOT NULL CONSTRAINT DF_ETD_Value DEFAULT (0),
    SubmittedAt       datetime2(3)   NULL,
    RespondedAt       datetime2(3)   NULL,
    CreatedAt         datetime2(3)   NOT NULL CONSTRAINT DF_ETD_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int            NOT NULL,
    ModifiedAt        datetime2(3)   NULL,
    ModifiedBy        int            NULL,
    CONSTRAINT CK_ETD_Status CHECK ([Status] BETWEEN 1 AND 6),
    CONSTRAINT CK_ETD_Uit CHECK ([Status] <> 3 OR (Uit IS NOT NULL AND UitValidUntil IS NOT NULL)),
    CONSTRAINT FK_ETD_Purpose FOREIGN KEY (OperationTypeCode, PurposeCode) REFERENCES core.ETransportPurpose (OperationTypeCode, Code)
);
CREATE UNIQUE INDEX UX_ETD_Note ON sales.ETransportDeclaration (DeliveryNoteId, Seq);
CREATE UNIQUE INDEX UX_ETD_Uit ON sales.ETransportDeclaration (Uit) WHERE Uit IS NOT NULL;
CREATE UNIQUE INDEX UX_ETD_Request ON sales.ETransportDeclaration (RequestId) WHERE RequestId IS NOT NULL;
CREATE INDEX IX_ETD_Status ON sales.ETransportDeclaration (CompanyId, [Status]);
GO

-- Raportul de consum al consignatiei (V4 3.10). Status: 1 Ciorna · 3 Validat · 4 Facturat (V5) · 9 Anulat. Source: 1 manual · 2 import.
CREATE TABLE sales.ConsignmentReport (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ConsignmentReport PRIMARY KEY,
    CompanyId              int            NOT NULL CONSTRAINT FK_ConsignmentReport_Company REFERENCES core.Company (Id),
    Number                 nvarchar(30)   NULL,
    DocDate                date           NOT NULL,
    PartnerId              int            NOT NULL CONSTRAINT FK_ConsignmentReport_Partner REFERENCES core.Partner (Id),
    ConsignmentWarehouseId int            NOT NULL,
    PeriodFrom             date           NOT NULL,
    PeriodTo               date           NOT NULL,
    [Status]               tinyint        NOT NULL CONSTRAINT DF_ConsignmentReport_Status DEFAULT (1),
    Source                 tinyint        NOT NULL CONSTRAINT DF_ConsignmentReport_Source DEFAULT (1),
    Note                   nvarchar(500)  NULL,
    ValidatedAt            datetime2(3)   NULL,
    ValidatedBy            int            NULL,
    CreatedAt              datetime2(3)   NOT NULL CONSTRAINT DF_ConsignmentReport_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy              int            NOT NULL,
    ModifiedAt             datetime2(3)   NULL,
    ModifiedBy             int            NULL,
    RowVersion             rowversion     NOT NULL,
    CONSTRAINT CK_ConsignmentReport CHECK ([Status] IN (1, 3, 4, 9) AND Source IN (1, 2) AND PeriodTo >= PeriodFrom
        AND ([Status] IN (1, 9) OR Number IS NOT NULL))
);
CREATE UNIQUE INDEX UX_ConsignmentReport_Number ON sales.ConsignmentReport (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_ConsignmentReport_Partner ON sales.ConsignmentReport (CompanyId, PartnerId, PeriodTo);
GO

CREATE TABLE sales.ConsignmentReportLine (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ConsignmentReportLine PRIMARY KEY,
    ReportId      bigint         NOT NULL CONSTRAINT FK_CRL_Report REFERENCES sales.ConsignmentReport (Id),
    [LineNo]      smallint       NOT NULL,
    ItemVariantId int            NOT NULL CONSTRAINT FK_CRL_Variant REFERENCES core.ItemVariant (Id),
    QtyBase       decimal(19,6)  NOT NULL,
    CONSTRAINT UQ_CRL UNIQUE (ReportId, [LineNo]),
    CONSTRAINT CK_CRL_Qty CHECK (QtyBase > 0)
);
GO
