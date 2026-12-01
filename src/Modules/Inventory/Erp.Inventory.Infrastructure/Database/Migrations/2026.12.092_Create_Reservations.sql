-- Stocuri S5 (02.05, S5 2, 3.1–3.3, 7): rezervarile (ferme si provizorii, generice pe SKU sau specifice pe CKU sau serie), jurnalul lor,
-- rezervatul generic pe cheie (gestiune, depozit, SKU) si rezervatul specific pe randul de sold al CKU-ului, setarile noi ale firmei si regulile
-- de rezervare pe client. Abatere declarata de la SQL-11 pentru ReservationLog (fara RowVersion, doar adaugare) si de la SQL-19 pentru
-- ReservationBalance (derivat, actualizat in tranzactia rezervarii).

CREATE TABLE inv.Reservation (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Reservation PRIMARY KEY,
    CompanyId           int            NOT NULL CONSTRAINT FK_Reservation_Company REFERENCES core.Company (Id),
    Kind                tinyint        NOT NULL,      -- 1 ferma, 2 provizorie
    KindKey             AS CAST(Kind AS tinyint) PERSISTED,
    DepotId             int            NULL CONSTRAINT FK_Reservation_Depot REFERENCES inv.Depot (Id),
    DepotKey            AS ISNULL(DepotId, 0) PERSISTED,
    WarehouseId         int            NOT NULL CONSTRAINT FK_Reservation_Warehouse REFERENCES inv.Warehouse (Id),
    ItemVariantId       int            NOT NULL CONSTRAINT FK_Reservation_ItemVariant REFERENCES core.ItemVariant (Id),
    LotId               int            NULL CONSTRAINT FK_Reservation_Lot REFERENCES inv.Lot (Id),
    SerialId            int            NULL CONSTRAINT FK_Reservation_Serial REFERENCES inv.Serial (Id),
    SourceModule        varchar(20)    NOT NULL,      -- 'SALES', 'INV', 'PROD', 'ECOM', 'MANUAL'
    SourceDocumentType  varchar(20)    NOT NULL,
    SourceDocumentId    bigint         NOT NULL,
    SourceLineId        bigint         NOT NULL,
    PartnerId           int            NULL CONSTRAINT FK_Reservation_Partner REFERENCES core.Partner (Id),
    RequiredDate        date           NOT NULL,
    Priority            tinyint        NOT NULL CONSTRAINT DF_Reservation_Priority DEFAULT (5),
    QtyRequested        decimal(19,6)  NOT NULL,
    QtyReserved         decimal(19,6)  NOT NULL,
    QtyWaiting          decimal(19,6)  NOT NULL,
    QtyConsumed         decimal(19,6)  NOT NULL CONSTRAINT DF_Reservation_QtyConsumed DEFAULT (0),
    QtyReleased         decimal(19,6)  NOT NULL CONSTRAINT DF_Reservation_QtyReleased DEFAULT (0),
    Status              tinyint        NOT NULL,      -- 1 Activa, 2 In asteptare, 3 Partial livrata, 4 Livrata, 5 Expirata, 6 Anulata, 7 Neacoperita
    ExpiresAt           datetime2(0)   NULL,
    Reason              nvarchar(400)  NULL,
    CreatedAt           datetime2(3)   NOT NULL CONSTRAINT DF_Reservation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int            NOT NULL,
    ModifiedAt          datetime2(3)   NULL,
    ModifiedBy          int            NULL,
    RowVersion          rowversion     NOT NULL,
    CONSTRAINT CK_Reservation_Kind CHECK (Kind IN (1, 2)),
    CONSTRAINT CK_Reservation_Status CHECK (Status BETWEEN 1 AND 7),
    CONSTRAINT CK_Reservation_Priority CHECK (Priority BETWEEN 1 AND 9),
    CONSTRAINT CK_Reservation_Qty CHECK (QtyRequested > 0 AND QtyReserved >= 0 AND QtyWaiting >= 0 AND QtyConsumed >= 0 AND QtyReleased >= 0
        AND QtyRequested = QtyReserved + QtyWaiting AND QtyConsumed + QtyReleased <= QtyReserved),
    CONSTRAINT CK_Reservation_Serial CHECK (SerialId IS NULL OR QtyRequested = 1),
    CONSTRAINT CK_Reservation_TentativeNoWaiting CHECK (Kind = 1 OR QtyWaiting = 0)
);
CREATE UNIQUE INDEX UX_Reservation_SourceLine ON inv.Reservation (SourceModule, SourceLineId, KindKey) WHERE Status IN (1, 2, 3, 7);
CREATE INDEX IX_Reservation_Key ON inv.Reservation (WarehouseId, ItemVariantId, Status)
    INCLUDE (DepotKey, LotId, SerialId, Kind, QtyReserved, QtyConsumed, QtyReleased, QtyWaiting, Priority, RequiredDate);
CREATE INDEX IX_Reservation_Expiry ON inv.Reservation (ExpiresAt) WHERE Status IN (1, 3);
CREATE INDEX IX_Reservation_Company_Status ON inv.Reservation (CompanyId, Status) INCLUDE (WarehouseId, ItemVariantId);
CREATE INDEX IX_Reservation_LotId ON inv.Reservation (LotId) WHERE LotId IS NOT NULL;
CREATE INDEX IX_Reservation_SerialId ON inv.Reservation (SerialId) WHERE SerialId IS NOT NULL;
CREATE INDEX IX_Reservation_PartnerId ON inv.Reservation (PartnerId) WHERE PartnerId IS NOT NULL;
GO

CREATE TABLE inv.ReservationLog (
    Id                   bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReservationLog PRIMARY KEY,
    ReservationId        bigint         NOT NULL CONSTRAINT FK_ReservationLog_Reservation REFERENCES inv.Reservation (Id),
    Action               tinyint        NOT NULL,      -- 1 creare, 2 ajustare, 3 consum, 4 eliberare, 5 expirare, 6 anulare, 7 neacoperire, 8 alocare, 9 preluare, 10 prelungire, 11 prioritate
    QtyDelta             decimal(19,6)  NOT NULL,      -- schimbarea cantitatii blocate (rezervat deschis)
    QtyReserved          decimal(19,6)  NOT NULL,
    QtyWaiting           decimal(19,6)  NOT NULL,
    QtyConsumed          decimal(19,6)  NOT NULL,
    Status               tinyint        NOT NULL,
    RelatedReservationId bigint         NULL CONSTRAINT FK_ReservationLog_Reservation_Related REFERENCES inv.Reservation (Id),
    SourceDocumentType   varchar(30)    NULL,          -- documentul care a produs schimbarea (livrarea, bonul POS)
    SourceDocumentId     bigint         NULL,
    Reason               nvarchar(400)  NULL,
    CreatedAt            datetime2(3)   NOT NULL CONSTRAINT DF_ReservationLog_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy            int            NOT NULL,
    CONSTRAINT CK_ReservationLog_Action CHECK (Action BETWEEN 1 AND 11)
);
CREATE INDEX IX_ReservationLog_Reservation ON inv.ReservationLog (ReservationId, CreatedAt);
CREATE INDEX IX_ReservationLog_Related ON inv.ReservationLog (RelatedReservationId) WHERE RelatedReservationId IS NOT NULL;
GO

CREATE TABLE inv.ReservationBalance (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReservationBalance PRIMARY KEY,
    WarehouseId        int            NOT NULL CONSTRAINT FK_ReservationBalance_Warehouse REFERENCES inv.Warehouse (Id),
    DepotId            int            NULL CONSTRAINT FK_ReservationBalance_Depot REFERENCES inv.Depot (Id),
    DepotKey           AS ISNULL(DepotId, 0) PERSISTED,
    ItemVariantId      int            NOT NULL CONSTRAINT FK_ReservationBalance_ItemVariant REFERENCES core.ItemVariant (Id),
    GenericReservedQty decimal(19,6)  NOT NULL CONSTRAINT DF_ReservationBalance_GenericReservedQty DEFAULT (0),
    ModifiedAt         datetime2(3)   NULL,
    CONSTRAINT CK_ReservationBalance_GenericReservedQty CHECK (GenericReservedQty >= 0)
);
CREATE UNIQUE INDEX UX_ReservationBalance_Key ON inv.ReservationBalance (WarehouseId, DepotKey, ItemVariantId) INCLUDE (GenericReservedQty);
GO

ALTER TABLE inv.Stock ADD ReservedQty decimal(19,6) NOT NULL CONSTRAINT DF_Stock_ReservedQty DEFAULT (0);
GO
ALTER TABLE inv.Stock ADD CONSTRAINT CK_Stock_ReservedQty CHECK (ReservedQty >= 0);
GO

ALTER TABLE inv.StockSettings ADD
    AutoAllocateWaiting bit     NOT NULL CONSTRAINT DF_StockSettings_AutoAllocateWaiting DEFAULT (1),
    ReservationWarnDays tinyint NOT NULL CONSTRAINT DF_StockSettings_ReservationWarnDays DEFAULT (2);
GO

CREATE TABLE inv.PartnerReservationRule (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PartnerReservationRule PRIMARY KEY,
    CompanyId   int               NOT NULL CONSTRAINT FK_PartnerReservationRule_Company REFERENCES core.Company (Id),
    PartnerId   int               NOT NULL CONSTRAINT FK_PartnerReservationRule_Partner REFERENCES core.Partner (Id),
    ExpiryDays  smallint          NULL,
    Priority    tinyint           NULL,
    CreatedAt   datetime2(3)      NOT NULL CONSTRAINT DF_PartnerReservationRule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy   int               NOT NULL,
    ModifiedAt  datetime2(3)      NULL,
    ModifiedBy  int               NULL,
    RowVersion  rowversion        NOT NULL,
    CONSTRAINT CK_PartnerReservationRule_ExpiryDays CHECK (ExpiryDays IS NULL OR ExpiryDays BETWEEN 0 AND 3650),
    CONSTRAINT CK_PartnerReservationRule_Priority CHECK (Priority IS NULL OR Priority BETWEEN 1 AND 9)
);
CREATE UNIQUE INDEX UX_PartnerReservationRule_Partner ON inv.PartnerReservationRule (CompanyId, PartnerId);
CREATE INDEX IX_PartnerReservationRule_PartnerId ON inv.PartnerReservationRule (PartnerId);
GO

-- Miscarile unui apel al portului, dupa inregistrare (inv.usp_Reservation_Consume): cheia, cantitatea cu semn si linia a carei rezervare o
-- consuma livrarea (StockMovementRequest.ConsumesReservationOfSourceLineId), ca TVP (SP-07).
CREATE TYPE inv.tt_ReservationMove AS TABLE (
    RowNo                int            NOT NULL PRIMARY KEY,
    WarehouseId          int            NOT NULL,
    DepotId              int            NULL,
    ItemVariantId        int            NOT NULL,
    LotId                int            NULL,
    SerialId             int            NULL,
    QtyBase              decimal(19,6)  NOT NULL,
    IsReversal           bit            NOT NULL,
    ConsumesSourceLineId bigint         NULL
);
GO

-- Cheile de stoc atinse (gestiune, depozit, SKU), pentru inv.usp_Reservation_Uncover.
CREATE TYPE inv.tt_StockKey AS TABLE (
    WarehouseId   int NOT NULL,
    DepotKey      int NOT NULL,
    ItemVariantId int NOT NULL,
    PRIMARY KEY (WarehouseId, DepotKey, ItemVariantId)
);
GO
