-- 02.15 M4 Operatiile, pasul M4.1: tipurile de miscare M4 in jurnalul valorilor (toate o data, decizia 1 a detalierii M4), motivul de miscare
-- (fa.AssetReason Kind 7) si bonul de miscare (M4 3.1: fa.AssetTransfer, fa.AssetTransferLine, tipul salvarii).

-- MIG-02: constrangerea livrata se reface aici, nu in scriptul 2026.12.186.
ALTER TABLE fa.AssetLedger DROP CONSTRAINT CK_AssetLedger_MovementType;
ALTER TABLE fa.AssetLedger ADD CONSTRAINT CK_AssetLedger_MovementType CHECK (MovementType IN ('INTAKE', 'ADJUST', 'DEPRECIATION', 'IMPROVEMENT',
    'IMPAIRMENT', 'IMPAIRMENT_REVERSAL', 'REVALUATION', 'REVALUATION_TRANSFER', 'DISPOSAL', 'RECLASS', 'RECLASS_OUT', 'RECLASS_IN', 'TRANSFER',
    'COMPOSE', 'MERGE_OUT', 'MERGE_IN', 'SPLIT_OUT', 'SPLIT_IN'));
GO

-- Kind 7: motivul bonului de miscare (nomenclatorul TransferReason din M4 3.1, tinut in motivele modulului).
ALTER TABLE fa.AssetReason DROP CONSTRAINT CK_AssetReason_Kind;
ALTER TABLE fa.AssetReason ADD CONSTRAINT CK_AssetReason_Kind CHECK (Kind BETWEEN 1 AND 7);
GO

-- Bonul de miscare (BMF). Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat (M4 2 regula 1). RequiresReceipt: copiat la validare din tranzactie
-- (DefaultsJson requireReceiverConfirmation); bonul validat asteapta primirea pana confirma toate liniile.
CREATE TABLE fa.AssetTransfer (
    Id                   bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetTransfer PRIMARY KEY,
    CompanyId            int               NOT NULL CONSTRAINT FK_AssetTransfer_Company REFERENCES core.Company(Id),
    TransactionTypeId    int               NOT NULL CONSTRAINT FK_AssetTransfer_TransactionType REFERENCES core.TransactionType(Id),
    Number               nvarchar(30)      NULL,
    NumberKey            AS UPPER(Number) PERSISTED,
    DocumentDate         date              NOT NULL,
    ReasonId             int               NULL CONSTRAINT FK_AssetTransfer_Reason REFERENCES fa.AssetReason(Id),
    FromEmployeeId       int               NULL CONSTRAINT FK_AssetTransfer_FromEmployee REFERENCES core.Employee(Id),
    ToEmployeeId         int               NULL CONSTRAINT FK_AssetTransfer_ToEmployee REFERENCES core.Employee(Id),
    RequiresReceipt      bit               NOT NULL CONSTRAINT DF_AssetTransfer_RequiresReceipt DEFAULT (0),
    Status               tinyint           NOT NULL CONSTRAINT DF_AssetTransfer_Status DEFAULT (1)
                                           CONSTRAINT CK_AssetTransfer_Status CHECK (Status IN (1, 3, 8, 9)),
    Notes                nvarchar(1000)    NULL,
    ValidatedAt          datetime2(3)      NULL,
    ValidatedBy          int               NULL,
    ReversalDate         date              NULL,
    ReversalReason       nvarchar(500)     NULL,
    ReversedAt           datetime2(3)      NULL,
    ReversedBy           int               NULL,
    CreatedAt            datetime2(3)      NOT NULL CONSTRAINT DF_AssetTransfer_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy            int               NOT NULL,
    ModifiedAt           datetime2(3)      NULL,
    ModifiedBy           int               NULL,
    RowVersion           rowversion        NOT NULL,
    CONSTRAINT CK_AssetTransfer_Number CHECK (Status IN (1, 9) OR Number IS NOT NULL),
    CONSTRAINT CK_AssetTransfer_Reversal CHECK (Status <> 8 OR ReversalDate IS NOT NULL)
);
CREATE UNIQUE INDEX UX_AssetTransfer_Company_Number ON fa.AssetTransfer (CompanyId, NumberKey) WHERE Number IS NOT NULL;
CREATE INDEX IX_AssetTransfer_Company_Date ON fa.AssetTransfer (CompanyId, DocumentDate);
CREATE INDEX IX_AssetTransfer_TransactionType ON fa.AssetTransfer (TransactionTypeId);
CREATE INDEX IX_AssetTransfer_Reason ON fa.AssetTransfer (ReasonId) WHERE ReasonId IS NOT NULL;
CREATE INDEX IX_AssetTransfer_FromEmployee ON fa.AssetTransfer (FromEmployeeId) WHERE FromEmployeeId IS NOT NULL;
CREATE INDEX IX_AssetTransfer_ToEmployee ON fa.AssetTransfer (ToEmployeeId) WHERE ToEmployeeId IS NOT NULL;
GO

-- O fisa mutata: locul nou; locul vechi (From*) se fixeaza la validare din fa.AssetPlacement, pana atunci se citeste. Primirea pe linie (scanarea
-- etichetei sau confirmarea in aplicatie).
CREATE TABLE fa.AssetTransferLine (
    Id                         bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetTransferLine PRIMARY KEY,
    AssetTransferId            bigint            NOT NULL CONSTRAINT FK_AssetTransferLine_Transfer REFERENCES fa.AssetTransfer(Id),
    LineNumber                 smallint          NOT NULL,
    AssetId                    bigint            NOT NULL CONSTRAINT FK_AssetTransferLine_Asset REFERENCES fa.Asset(Id),
    FromLocationId             int               NULL CONSTRAINT FK_AssetTransferLine_FromLocation REFERENCES core.Location(Id),
    FromResponsibleEmployeeId  int               NULL CONSTRAINT FK_AssetTransferLine_FromEmployee REFERENCES core.Employee(Id),
    FromCostCenterId           int               NULL CONSTRAINT FK_AssetTransferLine_FromCostCenter REFERENCES core.DimensionValue(Id),
    FromDepartmentId           int               NULL CONSTRAINT FK_AssetTransferLine_FromDepartment REFERENCES core.DimensionValue(Id),
    LocationId                 int               NULL CONSTRAINT FK_AssetTransferLine_Location REFERENCES core.Location(Id),
    ResponsibleEmployeeId      int               NULL CONSTRAINT FK_AssetTransferLine_Employee REFERENCES core.Employee(Id),
    CostCenterId               int               NULL CONSTRAINT FK_AssetTransferLine_CostCenter REFERENCES core.DimensionValue(Id),
    DepartmentId               int               NULL CONSTRAINT FK_AssetTransferLine_Department REFERENCES core.DimensionValue(Id),
    ReceivedAt                 datetime2(3)      NULL,
    ReceivedBy                 int               NULL
);
CREATE UNIQUE INDEX UX_AssetTransferLine_Doc_LineNumber ON fa.AssetTransferLine (AssetTransferId, LineNumber);
CREATE UNIQUE INDEX UX_AssetTransferLine_Doc_Asset ON fa.AssetTransferLine (AssetTransferId, AssetId);
CREATE INDEX IX_AssetTransferLine_Asset ON fa.AssetTransferLine (AssetId);
CREATE INDEX IX_AssetTransferLine_FromLocation ON fa.AssetTransferLine (FromLocationId) WHERE FromLocationId IS NOT NULL;
CREATE INDEX IX_AssetTransferLine_FromEmployee ON fa.AssetTransferLine (FromResponsibleEmployeeId) WHERE FromResponsibleEmployeeId IS NOT NULL;
CREATE INDEX IX_AssetTransferLine_FromCostCenter ON fa.AssetTransferLine (FromCostCenterId) WHERE FromCostCenterId IS NOT NULL;
CREATE INDEX IX_AssetTransferLine_FromDepartment ON fa.AssetTransferLine (FromDepartmentId) WHERE FromDepartmentId IS NOT NULL;
CREATE INDEX IX_AssetTransferLine_Location ON fa.AssetTransferLine (LocationId) WHERE LocationId IS NOT NULL;
CREATE INDEX IX_AssetTransferLine_Employee ON fa.AssetTransferLine (ResponsibleEmployeeId) WHERE ResponsibleEmployeeId IS NOT NULL;
CREATE INDEX IX_AssetTransferLine_CostCenter ON fa.AssetTransferLine (CostCenterId) WHERE CostCenterId IS NOT NULL;
CREATE INDEX IX_AssetTransferLine_Department ON fa.AssetTransferLine (DepartmentId) WHERE DepartmentId IS NOT NULL;
GO

CREATE TYPE fa.AssetTransferLineList AS TABLE (
    LineNumber             smallint  NOT NULL PRIMARY KEY,
    AssetId                bigint    NOT NULL,
    LocationId             int       NULL,
    ResponsibleEmployeeId  int       NULL,
    CostCenterId           int       NULL,
    DepartmentId           int       NULL
);
GO
