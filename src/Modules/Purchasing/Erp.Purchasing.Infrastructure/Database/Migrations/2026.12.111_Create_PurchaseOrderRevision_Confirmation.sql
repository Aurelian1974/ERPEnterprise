-- Achizitii A3.2 (02.04, A3 3.5, 4.4–4.7): reviziile comenzii, jurnalul confirmarilor furnizorului si jurnalul reamintirilor automate. Doar adaugare
-- (SP-21): reviziile si confirmarile nu se modifica. ScheduleId din confirmare nu are cheie straina: o revizie poate reface livrarile unei linii, iar
-- jurnalul pastreaza ce a fost confirmat atunci.

-- O revizie care cere reaprobare: starea de la care porneste (3 sau 6) se pastreaza pana la decizie, ca decizia sa o poata reface (A3 4.6).
ALTER TABLE purch.PurchaseOrder ADD PendingRevisionStatus tinyint NULL;
GO

CREATE TABLE purch.PurchaseOrderRevision (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseOrderRevision PRIMARY KEY,
    OrderId             bigint            NOT NULL CONSTRAINT FK_PurchaseOrderRevision_Order REFERENCES purch.PurchaseOrder (Id),
    Revision            smallint          NOT NULL,
    ChangedAt           datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseOrderRevision_ChangedAt DEFAULT (sysutcdatetime()),
    ChangedBy           int               NOT NULL,
    Reason              nvarchar(500)     NOT NULL,
    SnapshotJson        nvarchar(max)     NOT NULL,
    NetAmountRonBefore  decimal(19,4)     NOT NULL,
    NetAmountRonAfter   decimal(19,4)     NOT NULL,
    RequiredReapproval  bit               NOT NULL CONSTRAINT DF_PurchaseOrderRevision_RequiredReapproval DEFAULT (0),
    SentAt              datetime2(3)      NULL,
    CONSTRAINT UQ_PurchaseOrderRevision UNIQUE (OrderId, Revision),
    CONSTRAINT CK_PurchaseOrderRevision_Json CHECK (ISJSON(SnapshotJson) = 1)
);
GO
CREATE TRIGGER purch.TR_PurchaseOrderRevision_AppendOnly ON purch.PurchaseOrderRevision
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    -- Singura modificare permisa: completarea datei trimiterii (SentAt) a unei revizii care a asteptat aprobarea.
    IF EXISTS (SELECT 1 FROM deleted AS d WHERE NOT EXISTS (SELECT 1 FROM inserted))
        THROW 50021, N'Reviziile comenzii se completează doar prin adăugare.', 1;
    IF UPDATE(Id) OR UPDATE(OrderId) OR UPDATE(Revision) OR UPDATE(ChangedAt) OR UPDATE(ChangedBy) OR UPDATE(Reason) OR UPDATE(SnapshotJson)
       OR UPDATE(NetAmountRonBefore) OR UPDATE(NetAmountRonAfter) OR UPDATE(RequiredReapproval)
        THROW 50021, N'Reviziile comenzii se completează doar prin adăugare.', 1;
    UPDATE r SET SentAt = i.SentAt FROM purch.PurchaseOrderRevision AS r JOIN inserted AS i ON i.Id = r.Id WHERE r.SentAt IS NULL;
END;
GO

-- Source: 1 Manual (din emailul furnizorului), 2 Excel de confirmare, 3 EDI sau portal (viitor). Decision: 1 Acceptata, 2 Contestata.
CREATE TABLE purch.PurchaseOrderConfirmation (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseOrderConfirmation PRIMARY KEY,
    OrderId            bigint            NOT NULL CONSTRAINT FK_PurchaseOrderConfirmation_Order REFERENCES purch.PurchaseOrder (Id),
    LineId             bigint            NOT NULL CONSTRAINT FK_PurchaseOrderConfirmation_Line REFERENCES purch.PurchaseOrderLine (Id),
    ScheduleId         bigint            NULL,
    ConfirmedQty       decimal(19,6)     NULL,
    ConfirmedUnitPrice decimal(19,6)     NULL,
    ConfirmedDate      date              NULL,
    Source             tinyint           NOT NULL CONSTRAINT DF_PurchaseOrderConfirmation_Source DEFAULT (1),
    SupplierRef        nvarchar(100)     NULL,
    AttachmentId       int               NULL,
    RecordedAt         datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseOrderConfirmation_RecordedAt DEFAULT (sysutcdatetime()),
    RecordedBy         int               NOT NULL,
    Decision           tinyint           NOT NULL,
    DecisionReason     nvarchar(500)     NULL,
    CONSTRAINT CK_PurchaseOrderConfirmation_Source CHECK (Source IN (1, 2, 3)),
    CONSTRAINT CK_PurchaseOrderConfirmation_Decision CHECK (Decision IN (1, 2))
);
GO
CREATE INDEX IX_PurchaseOrderConfirmation_Order ON purch.PurchaseOrderConfirmation (OrderId, RecordedAt);
GO
CREATE TRIGGER purch.TR_PurchaseOrderConfirmation_AppendOnly ON purch.PurchaseOrderConfirmation
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    THROW 50021, N'Jurnalul confirmărilor se completează doar prin adăugare.', 1;
END;
GO

-- Reamintirile trimise de jobul zilnic (A3 4.5): o singura reamintire de fiecare fel pe comanda si zi, deci jobul e idempotent la repornire.
-- Kind: 1 neconfirmata, 2 livrare intarziata.
CREATE TABLE purch.PurchaseOrderReminder (
    Id           bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseOrderReminder PRIMARY KEY,
    CompanyId    int               NOT NULL CONSTRAINT FK_PurchaseOrderReminder_Company REFERENCES core.Company (Id),
    OrderId      bigint            NOT NULL CONSTRAINT FK_PurchaseOrderReminder_Order REFERENCES purch.PurchaseOrder (Id),
    Kind         tinyint           NOT NULL,
    ReminderDate date              NOT NULL,
    SentToSupplier bit             NOT NULL,
    CreatedAt    datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseOrderReminder_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT UQ_PurchaseOrderReminder UNIQUE (OrderId, Kind, ReminderDate),
    CONSTRAINT CK_PurchaseOrderReminder_Kind CHECK (Kind IN (1, 2))
);
GO
