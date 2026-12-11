-- 02.15 M6 Obiectele de inventar in folosinta, pasul M6.3 (M6 3.2, 3.3, 7): miscarile si iesirile din folosinta intr-un singur document fa.InUseOperation
-- (Kind 1 transfer OBT, 2 restituire OBR, 3 casare OBC-MAN, 4 lipsa OBC-LIP), cu liniile pe pozitii, comisia (casarea) si materialele recuperate.
-- Transferul si restituirea creeaza pozitii noi (ParentRecordId = pozitia sursa), cu acelasi numar individual: unicitatea numarului e numai pe
-- pozitiile create la dare (ParentRecordId NULL).

DROP INDEX UX_InUseRecord_Company_IndividualNumber ON fa.InUseRecord;
GO
CREATE UNIQUE INDEX UX_InUseRecord_Company_IndividualNumber ON fa.InUseRecord (CompanyId, IndividualNumberKey)
    WHERE IndividualNumber IS NOT NULL AND ParentRecordId IS NULL;
CREATE INDEX IX_InUseRecord_IndividualNumber ON fa.InUseRecord (CompanyId, IndividualNumberKey) WHERE IndividualNumber IS NOT NULL;
GO

-- Documentul: Kind 1 transfer, 2 restituire, 3 casare, 4 lipsa. Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat. Casarea poate avea gestiunea
-- materialelor recuperate si intrarea NIR-REC creata la validare (documentul de stoc RC).
CREATE TABLE fa.InUseOperation (
    Id                        bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InUseOperation PRIMARY KEY,
    CompanyId                 int               NOT NULL CONSTRAINT FK_InUseOperation_Company REFERENCES core.Company(Id),
    TransactionTypeId         int               NOT NULL CONSTRAINT FK_InUseOperation_TransactionType REFERENCES core.TransactionType(Id),
    Kind                      tinyint           NOT NULL CONSTRAINT CK_InUseOperation_Kind CHECK (Kind IN (1, 2, 3, 4)),
    Number                    nvarchar(30)      NULL,
    NumberKey                 AS UPPER(Number) PERSISTED,
    DocumentDate              date              NOT NULL,
    Status                    tinyint           NOT NULL CONSTRAINT DF_InUseOperation_Status DEFAULT (1)
                                                CONSTRAINT CK_InUseOperation_Status CHECK (Status IN (1, 3, 8, 9)),
    Reason                    nvarchar(500)     NULL,
    Notes                     nvarchar(1000)    NULL,
    RecoveryWarehouseId       int               NULL,
    RecoveryStockDocumentId   int               NULL,
    RecoveryStockNumber       nvarchar(30)      NULL,
    ValidatedAt               datetime2(3)      NULL,
    ValidatedBy               int               NULL,
    ReversalDate              date              NULL,
    ReversalReason            nvarchar(500)     NULL,
    ReversedAt                datetime2(3)      NULL,
    ReversedBy                int               NULL,
    CreatedAt                 datetime2(3)      NOT NULL CONSTRAINT DF_InUseOperation_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy                 int               NOT NULL,
    ModifiedAt                datetime2(3)      NULL,
    ModifiedBy                int               NULL,
    RowVersion                rowversion        NOT NULL,
    CONSTRAINT CK_InUseOperation_Number CHECK (Status IN (1, 9) OR Number IS NOT NULL),
    CONSTRAINT CK_InUseOperation_Reversal CHECK (Status <> 8 OR ReversalDate IS NOT NULL),
    CONSTRAINT CK_InUseOperation_Recovery CHECK (Kind = 3 OR RecoveryWarehouseId IS NULL)
);
CREATE UNIQUE INDEX UX_InUseOperation_Company_Number ON fa.InUseOperation (CompanyId, NumberKey) WHERE Number IS NOT NULL;
CREATE INDEX IX_InUseOperation_Company_Kind_Date ON fa.InUseOperation (CompanyId, Kind, DocumentDate);
CREATE INDEX IX_InUseOperation_TransactionType ON fa.InUseOperation (TransactionTypeId);
GO

-- O linie: pozitia si cantitatea (65754 peste cantitatea pozitiei); la transfer primitorul (persoana si/sau locatia, centrul de cost), la restituire
-- locatia de depozitare a obiectelor folosite si starea (1 bun, 2 uzat, 3 defect); la lipsa tratamentul (1 imputata catre angajat sau tert, cu suma,
-- scadenta si actul; 2 neimputabila; 3 acoperita de asigurare). Valoarea si pozitia noua se scriu la validare.
CREATE TABLE fa.InUseOperationLine (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InUseOperationLine PRIMARY KEY,
    OperationId         bigint            NOT NULL CONSTRAINT FK_InUseOperationLine_Operation REFERENCES fa.InUseOperation(Id),
    LineNumber          smallint          NOT NULL,
    InUseRecordId       bigint            NOT NULL CONSTRAINT FK_InUseOperationLine_Record REFERENCES fa.InUseRecord(Id),
    Quantity            decimal(19,6)     NOT NULL CONSTRAINT CK_InUseOperationLine_Quantity CHECK (Quantity > 0),
    Value               decimal(19,2)     NULL,
    ToEmployeeId        int               NULL CONSTRAINT FK_InUseOperationLine_Employee REFERENCES core.Employee(Id),
    ToLocationId        int               NULL CONSTRAINT FK_InUseOperationLine_Location REFERENCES core.Location(Id),
    ToCostCenterId      int               NULL CONSTRAINT FK_InUseOperationLine_CostCenter REFERENCES core.DimensionValue(Id),
    Condition           tinyint           NULL CONSTRAINT CK_InUseOperationLine_Condition CHECK (Condition IN (1, 2, 3)),
    NewRecordId         bigint            NULL CONSTRAINT FK_InUseOperationLine_NewRecord REFERENCES fa.InUseRecord(Id),
    Treatment           tinyint           NULL CONSTRAINT CK_InUseOperationLine_Treatment CHECK (Treatment IN (1, 2, 3)),
    ChargeEmployeeId    int               NULL CONSTRAINT FK_InUseOperationLine_ChargeEmployee REFERENCES core.Employee(Id),
    ChargePartnerId     int               NULL CONSTRAINT FK_InUseOperationLine_ChargePartner REFERENCES core.Partner(Id),
    ChargeAmount        decimal(19,2)     NULL CONSTRAINT CK_InUseOperationLine_ChargeAmount CHECK (ChargeAmount >= 0),
    DueDate             date              NULL,
    DecisionRef         nvarchar(100)     NULL,
    Notes               nvarchar(500)     NULL,
    CONSTRAINT CK_InUseOperationLine_Charge CHECK (Treatment = 1 OR (ChargeEmployeeId IS NULL AND ChargePartnerId IS NULL AND ChargeAmount IS NULL)),
    CONSTRAINT CK_InUseOperationLine_ChargeTarget CHECK (ChargeEmployeeId IS NULL OR ChargePartnerId IS NULL)
);
CREATE UNIQUE INDEX UX_InUseOperationLine_Operation_Line ON fa.InUseOperationLine (OperationId, LineNumber);
CREATE INDEX IX_InUseOperationLine_Record ON fa.InUseOperationLine (InUseRecordId);
CREATE INDEX IX_InUseOperationLine_NewRecord ON fa.InUseOperationLine (NewRecordId) WHERE NewRecordId IS NOT NULL;
CREATE INDEX IX_InUseOperationLine_Employee ON fa.InUseOperationLine (ToEmployeeId) WHERE ToEmployeeId IS NOT NULL;
CREATE INDEX IX_InUseOperationLine_Location ON fa.InUseOperationLine (ToLocationId) WHERE ToLocationId IS NOT NULL;
CREATE INDEX IX_InUseOperationLine_CostCenter ON fa.InUseOperationLine (ToCostCenterId) WHERE ToCostCenterId IS NOT NULL;
CREATE INDEX IX_InUseOperationLine_ChargeEmployee ON fa.InUseOperationLine (ChargeEmployeeId) WHERE ChargeEmployeeId IS NOT NULL;
CREATE INDEX IX_InUseOperationLine_ChargePartner ON fa.InUseOperationLine (ChargePartnerId) WHERE ChargePartnerId IS NOT NULL;
GO

-- Comisia de casare (65770 fara comisie, un singur presedinte).
CREATE TABLE fa.InUseOperationMember (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InUseOperationMember PRIMARY KEY,
    OperationId        bigint            NOT NULL CONSTRAINT FK_InUseOperationMember_Operation REFERENCES fa.InUseOperation(Id),
    EmployeeId         int               NOT NULL CONSTRAINT FK_InUseOperationMember_Employee REFERENCES core.Employee(Id),
    IsChairman         bit               NOT NULL CONSTRAINT DF_InUseOperationMember_IsChairman DEFAULT (0),
    [Role]             nvarchar(100)     NULL
);
CREATE UNIQUE INDEX UX_InUseOperationMember_Operation_Employee ON fa.InUseOperationMember (OperationId, EmployeeId);
CREATE UNIQUE INDEX UX_InUseOperationMember_Chairman ON fa.InUseOperationMember (OperationId) WHERE IsChairman = 1;
CREATE INDEX IX_InUseOperationMember_Employee ON fa.InUseOperationMember (EmployeeId);
GO

-- Materialele recuperate la casare (intra in stoc prin portul Stocurilor, NIR-REC, la pretul de valorificare).
CREATE TABLE fa.InUseOperationRecovery (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InUseOperationRecovery PRIMARY KEY,
    OperationId        bigint            NOT NULL CONSTRAINT FK_InUseOperationRecovery_Operation REFERENCES fa.InUseOperation(Id),
    LineNumber         smallint          NOT NULL,
    ItemVariantId      int               NOT NULL CONSTRAINT FK_InUseOperationRecovery_Variant REFERENCES core.ItemVariant(Id),
    Qty                decimal(19,6)     NOT NULL CONSTRAINT CK_InUseOperationRecovery_Qty CHECK (Qty > 0),
    UnitPrice          decimal(19,6)     NOT NULL CONSTRAINT CK_InUseOperationRecovery_Price CHECK (UnitPrice >= 0),
    Amount             decimal(19,2)     NOT NULL CONSTRAINT CK_InUseOperationRecovery_Amount CHECK (Amount >= 0)
);
CREATE UNIQUE INDEX UX_InUseOperationRecovery_Operation_Line ON fa.InUseOperationRecovery (OperationId, LineNumber);
CREATE INDEX IX_InUseOperationRecovery_Variant ON fa.InUseOperationRecovery (ItemVariantId);
GO

-- Liniile trimise la salvare.
CREATE TYPE fa.InUseOperationLineList AS TABLE (
    LineNumber        smallint        NOT NULL PRIMARY KEY,
    InUseRecordId     bigint          NOT NULL,
    Quantity          decimal(19,6)   NOT NULL,
    ToEmployeeId      int             NULL,
    ToLocationId      int             NULL,
    ToCostCenterId    int             NULL,
    Condition         tinyint         NULL,
    Treatment         tinyint         NULL,
    ChargeEmployeeId  int             NULL,
    ChargePartnerId   int             NULL,
    ChargeAmount      decimal(19,2)   NULL,
    DueDate           date            NULL,
    DecisionRef       nvarchar(100)   NULL,
    Notes             nvarchar(500)   NULL
);
GO

-- Valoarea fiecarei linii la validare, calculata in aplicatie (IPrecisionService) din soldul pozitiei.
CREATE TYPE fa.InUseOperationValueList AS TABLE (
    LineId   bigint          NOT NULL PRIMARY KEY,
    Value    decimal(19,2)   NOT NULL
);
GO
