-- 02.15 M6 Obiectele de inventar in folosinta, pasul M6.1 (M6 2, 3.1, 7): darea in folosinta fa.InUseIssue (OBF) cu liniile, pozitia de evidenta
-- fa.InUseRecord (articol x persoana sau locatie x linia darii, cu valoarea unitara de la dare), jurnalul fa.InUseMovement (sursa cantitatii si a
-- valorii curente) si vederea indexata fa.vw_InUseBalance; setarea InUsePersonAnalytics (analiticul pe persoana al lui 8039).

ALTER TABLE fa.FixedAssetSettings ADD InUsePersonAnalytics bit NOT NULL CONSTRAINT DF_FixedAssetSettings_InUseAnalytics DEFAULT (0);
GO

-- Darea in folosinta (OBF). OBF-BC: din bonul de consum (sursa = documentul de stoc), nota extrabilantiera 8039 la validare; OBF-INI: preluarea
-- initiala, fara nota (soldul 8039 vine din balanta de deschidere). Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat.
CREATE TABLE fa.InUseIssue (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InUseIssue PRIMARY KEY,
    CompanyId             int               NOT NULL CONSTRAINT FK_InUseIssue_Company REFERENCES core.Company(Id),
    TransactionTypeId     int               NOT NULL CONSTRAINT FK_InUseIssue_TransactionType REFERENCES core.TransactionType(Id),
    Number                nvarchar(30)      NULL,
    NumberKey             AS UPPER(Number) PERSISTED,
    DocumentDate          date              NOT NULL,
    SourceStockIssueId    bigint            NULL,
    SourceNumber          nvarchar(30)      NULL,
    PostsOffBalance       bit               NOT NULL,
    Status                tinyint           NOT NULL CONSTRAINT DF_InUseIssue_Status DEFAULT (1)
                                            CONSTRAINT CK_InUseIssue_Status CHECK (Status IN (1, 3, 8, 9)),
    Notes                 nvarchar(1000)    NULL,
    ValidatedAt           datetime2(3)      NULL,
    ValidatedBy           int               NULL,
    ReversalDate          date              NULL,
    ReversalReason        nvarchar(500)     NULL,
    ReversedAt            datetime2(3)      NULL,
    ReversedBy            int               NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_InUseIssue_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL,
    ModifiedAt            datetime2(3)      NULL,
    ModifiedBy            int               NULL,
    RowVersion            rowversion        NOT NULL,
    CONSTRAINT CK_InUseIssue_Number CHECK (Status IN (1, 9) OR Number IS NOT NULL),
    CONSTRAINT CK_InUseIssue_Reversal CHECK (Status <> 8 OR ReversalDate IS NOT NULL)
);
CREATE UNIQUE INDEX UX_InUseIssue_Company_Number ON fa.InUseIssue (CompanyId, NumberKey) WHERE Number IS NOT NULL;
CREATE UNIQUE INDEX UX_InUseIssue_SourceStockIssue ON fa.InUseIssue (SourceStockIssueId) WHERE SourceStockIssueId IS NOT NULL AND Status IN (1, 3);
CREATE INDEX IX_InUseIssue_Company_Date ON fa.InUseIssue (CompanyId, DocumentDate);
CREATE INDEX IX_InUseIssue_TransactionType ON fa.InUseIssue (TransactionTypeId);
GO

-- O linie a darii: articolul (de tip obiect de inventar, 65753), cantitatea, valoarea unitara (costul de iesire din bon sau valoarea preluata), primitorul
-- (persoana si/sau locatia; fara ambele linia ramane in „De dat in folosinta”, 65751 la validare) si centrul de cost.
CREATE TABLE fa.InUseIssueLine (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InUseIssueLine PRIMARY KEY,
    InUseIssueId          bigint            NOT NULL CONSTRAINT FK_InUseIssueLine_Issue REFERENCES fa.InUseIssue(Id),
    LineNumber            smallint          NOT NULL,
    SourceLineId          bigint            NULL,
    ItemId                int               NOT NULL CONSTRAINT FK_InUseIssueLine_Item REFERENCES core.Item(Id),
    ItemVariantId         int               NULL CONSTRAINT FK_InUseIssueLine_ItemVariant REFERENCES core.ItemVariant(Id),
    Quantity              decimal(19,6)     NOT NULL CONSTRAINT CK_InUseIssueLine_Quantity CHECK (Quantity > 0),
    UnitValue             decimal(19,6)     NOT NULL CONSTRAINT CK_InUseIssueLine_UnitValue CHECK (UnitValue >= 0),
    Amount                decimal(19,2)     NOT NULL CONSTRAINT CK_InUseIssueLine_Amount CHECK (Amount >= 0),
    EmployeeId            int               NULL CONSTRAINT FK_InUseIssueLine_Employee REFERENCES core.Employee(Id),
    LocationId            int               NULL CONSTRAINT FK_InUseIssueLine_Location REFERENCES core.Location(Id),
    CostCenterId          int               NULL CONSTRAINT FK_InUseIssueLine_CostCenter REFERENCES core.DimensionValue(Id),
    Notes                 nvarchar(500)     NULL
);
CREATE UNIQUE INDEX UX_InUseIssueLine_Issue_LineNumber ON fa.InUseIssueLine (InUseIssueId, LineNumber);
CREATE INDEX IX_InUseIssueLine_Item ON fa.InUseIssueLine (ItemId);
CREATE INDEX IX_InUseIssueLine_ItemVariant ON fa.InUseIssueLine (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_InUseIssueLine_Employee ON fa.InUseIssueLine (EmployeeId) WHERE EmployeeId IS NOT NULL;
CREATE INDEX IX_InUseIssueLine_Location ON fa.InUseIssueLine (LocationId) WHERE LocationId IS NOT NULL;
CREATE INDEX IX_InUseIssueLine_CostCenter ON fa.InUseIssueLine (CostCenterId) WHERE CostCenterId IS NOT NULL;
GO

-- Pozitia de evidenta (M6 2 regula 1): locul ei (persoana si/sau locatia) nu se schimba; transferul si restituirea (M6.3) muta cantitatea pe o pozitie
-- noua (ParentRecordId), ca fisa la o data sa arate exact pozitiile de atunci (M6-A7). Pe bucata cantitatea e 1, cu numarul individual (OB 000731).
CREATE TABLE fa.InUseRecord (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InUseRecord PRIMARY KEY,
    CompanyId             int               NOT NULL CONSTRAINT FK_InUseRecord_Company REFERENCES core.Company(Id),
    ItemId                int               NOT NULL CONSTRAINT FK_InUseRecord_Item REFERENCES core.Item(Id),
    ItemVariantId         int               NULL CONSTRAINT FK_InUseRecord_ItemVariant REFERENCES core.ItemVariant(Id),
    EmployeeId            int               NULL CONSTRAINT FK_InUseRecord_Employee REFERENCES core.Employee(Id),
    LocationId            int               NULL CONSTRAINT FK_InUseRecord_Location REFERENCES core.Location(Id),
    CostCenterId          int               NULL CONSTRAINT FK_InUseRecord_CostCenter REFERENCES core.DimensionValue(Id),
    IssueId               bigint            NOT NULL CONSTRAINT FK_InUseRecord_Issue REFERENCES fa.InUseIssue(Id),
    IssueLineId           bigint            NOT NULL CONSTRAINT FK_InUseRecord_IssueLine REFERENCES fa.InUseIssueLine(Id),
    ParentRecordId        bigint            NULL CONSTRAINT FK_InUseRecord_Parent REFERENCES fa.InUseRecord(Id),
    IndividualNumber      nvarchar(30)      NULL,
    IndividualNumberKey   AS UPPER(IndividualNumber) PERSISTED,
    UnitValue             decimal(19,6)     NOT NULL,
    IssuedOn              date              NOT NULL,
    PlacedOn              date              NOT NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_InUseRecord_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL,
    CONSTRAINT CK_InUseRecord_Place CHECK (EmployeeId IS NOT NULL OR LocationId IS NOT NULL)
);
CREATE UNIQUE INDEX UX_InUseRecord_Company_IndividualNumber ON fa.InUseRecord (CompanyId, IndividualNumberKey) WHERE IndividualNumber IS NOT NULL;
CREATE INDEX IX_InUseRecord_Employee ON fa.InUseRecord (EmployeeId) INCLUDE (ItemId, LocationId) WHERE EmployeeId IS NOT NULL;
CREATE INDEX IX_InUseRecord_Location ON fa.InUseRecord (LocationId) WHERE LocationId IS NOT NULL;
CREATE INDEX IX_InUseRecord_Company_Item ON fa.InUseRecord (CompanyId, ItemId);
CREATE INDEX IX_InUseRecord_ItemVariant ON fa.InUseRecord (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_InUseRecord_CostCenter ON fa.InUseRecord (CostCenterId) WHERE CostCenterId IS NOT NULL;
CREATE INDEX IX_InUseRecord_Issue ON fa.InUseRecord (IssueId);
CREATE INDEX IX_InUseRecord_IssueLine ON fa.InUseRecord (IssueLineId);
CREATE INDEX IX_InUseRecord_Parent ON fa.InUseRecord (ParentRecordId) WHERE ParentRecordId IS NOT NULL;
GO

-- Jurnalul pozitiilor (M6 2 regula 2): fiecare document scrie randuri cu cantitate si valoare, + sau −. MovementType: ISSUE (darea), TRANSFER_OUT,
-- TRANSFER_IN, RETURN_OUT, RETURN_IN (M6.3), WRITE_OFF (casarea sau lipsa, M6.3), REVERSAL (stornarea documentului).
CREATE TABLE fa.InUseMovement (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InUseMovement PRIMARY KEY,
    InUseRecordId         bigint            NOT NULL CONSTRAINT FK_InUseMovement_Record REFERENCES fa.InUseRecord(Id),
    MovementDate          date              NOT NULL,
    MovementType          varchar(15)       NOT NULL CONSTRAINT CK_InUseMovement_Type
                                            CHECK (MovementType IN ('ISSUE', 'TRANSFER_OUT', 'TRANSFER_IN', 'RETURN_OUT', 'RETURN_IN', 'WRITE_OFF', 'REVERSAL')),
    DocumentType          varchar(60)       NOT NULL,
    DocumentId            bigint            NOT NULL,
    QuantityDelta         decimal(19,6)     NOT NULL,
    ValueDelta            decimal(19,2)     NOT NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_InUseMovement_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL
);
CREATE INDEX IX_InUseMovement_Record_Date ON fa.InUseMovement (InUseRecordId, MovementDate);
CREATE INDEX IX_InUseMovement_Document ON fa.InUseMovement (DocumentType, DocumentId);
GO

-- Cantitatea si valoarea curenta pe pozitie (suma jurnalului); valoarea la o data trecuta se calculeaza din jurnal.
CREATE VIEW fa.vw_InUseBalance
WITH SCHEMABINDING
AS
SELECT m.InUseRecordId,
       SUM(m.QuantityDelta) AS Quantity,
       SUM(m.ValueDelta) AS Value,
       COUNT_BIG(*) AS EntryCount
FROM fa.InUseMovement AS m
GROUP BY m.InUseRecordId;
GO
CREATE UNIQUE CLUSTERED INDEX UX_vw_InUseBalance ON fa.vw_InUseBalance (InUseRecordId);
GO

-- Liniile darii, de la aplicatie (valoarea liniei calculata in C# cu IPrecisionService).
CREATE TYPE fa.InUseIssueLineList AS TABLE (
    LineNumber     smallint        NOT NULL PRIMARY KEY,
    SourceLineId   bigint          NULL,
    ItemId         int             NOT NULL,
    ItemVariantId  int             NULL,
    Quantity       decimal(19,6)   NOT NULL,
    UnitValue      decimal(19,6)   NOT NULL,
    Amount         decimal(19,2)   NOT NULL,
    EmployeeId     int             NULL,
    LocationId     int             NULL,
    CostCenterId   int             NULL,
    Notes          nvarchar(500)   NULL
);
GO

-- Pozitiile create la validarea darii, calculate in C# (IPrecisionService): pe bucata, cate o pozitie cu cantitatea 1 si valoarea ei (suma pe linie =
-- valoarea liniei); altfel o pozitie pe linie. Seq numara bucatile liniei.
CREATE TYPE fa.InUseRecordValueList AS TABLE (
    IssueLineId    bigint          NOT NULL,
    Seq            smallint        NOT NULL,
    Quantity       decimal(19,6)   NOT NULL,
    Value          decimal(19,2)   NOT NULL,
    PRIMARY KEY (IssueLineId, Seq)
);
GO
