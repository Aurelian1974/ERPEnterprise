-- 02.15 M4 3.1, pasul M4.1c (deciziile din 10.12.2026): gestiunea se alege la intrare, la preluarea initiala (linia intrarii, copiata pe locul
-- fisei la validare) si la punerea in functiune (linia PIF-ului: un loc nou de la data PIF, cu aceeasi locatie), plus nota de repartizare a
-- soldurilor de pe contul sintetic pe analiticele de loc si gestiune (fa.AnalyticAllocation), la activarea analiticelor pe o firma cu solduri.
-- Tipurile fa.AssetIntakeLineList si fa.AssetCommissioningLineList se refac cu CustodyId (procedurile care le folosesc se recreeaza din
-- Programmability).

ALTER TABLE fa.AssetIntakeLine ADD CustodyId int NULL CONSTRAINT FK_AssetIntakeLine_Custody REFERENCES fa.AssetCustody (Id);
GO

CREATE INDEX IX_AssetIntakeLine_Custody ON fa.AssetIntakeLine (CustodyId) WHERE CustodyId IS NOT NULL;
GO

ALTER TABLE fa.AssetCommissioningLine ADD CustodyId int NULL CONSTRAINT FK_AssetCommissioningLine_Custody REFERENCES fa.AssetCustody (Id);
GO

CREATE INDEX IX_AssetCommissioningLine_Custody ON fa.AssetCommissioningLine (CustodyId) WHERE CustodyId IS NOT NULL;
GO

DROP PROCEDURE IF EXISTS fa.usp_AssetIntake_Save;
DROP PROCEDURE IF EXISTS fa.usp_AssetIntake_SaveDetails;
DROP PROCEDURE IF EXISTS fa.usp_AssetCommissioning_Save;
DROP TYPE fa.AssetIntakeLineList;
DROP TYPE fa.AssetCommissioningLineList;
GO

CREATE TYPE fa.AssetIntakeLineList AS TABLE (
    LineNumber             smallint       NOT NULL PRIMARY KEY,
    Name                   nvarchar(200)  NOT NULL,
    ItemId                 int            NULL,
    ItemVariantId          int            NULL,
    AssetGroupId           int            NOT NULL,
    ClassificationId       int            NULL,
    IntakeValue            decimal(19,4)  NOT NULL,
    NonDeductibleVat       decimal(19,4)  NOT NULL,
    AdditionalCost         decimal(19,4)  NOT NULL,
    LocationId             int            NULL,
    ResponsibleEmployeeId  int            NULL,
    CostCenterId           int            NULL,
    DepartmentId           int            NULL,
    SerialNumber           nvarchar(100)  NULL,
    ManufactureYear        smallint       NULL,
    WarrantyUntil          date           NULL,
    ParentLineNumber       smallint       NULL,
    SupplierPartnerId      int            NULL,
    SourceDocumentType     varchar(40)    NULL,
    SourceDocumentId       bigint         NULL,
    SourceLineId           bigint         NULL,
    Notes                  nvarchar(1000) NULL,
    CustodyId              int            NULL
);
GO

CREATE TYPE fa.AssetCommissioningLineList AS TABLE (
    LineNumber          smallint       NOT NULL PRIMARY KEY,
    SourceDocumentType  varchar(40)    NOT NULL,
    SourceDocumentId    bigint         NOT NULL,
    SourceLineId        bigint         NOT NULL,
    Finding             tinyint        NOT NULL,
    Observations        nvarchar(500)  NULL,
    CustodyId           int            NULL
);
GO

-- Repartizarea soldurilor pe analitice (fara serie; referinta notei e REP-<Id>). Status: 3 Validata · 8 Stornata. Liniile pastreaza soldurile
-- BOOK mutate si analiticul la data repartizarii, pentru stornare.
CREATE TABLE fa.AnalyticAllocation (
    Id                     bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AnalyticAllocation PRIMARY KEY,
    CompanyId              int               NOT NULL CONSTRAINT FK_AnalyticAllocation_Company REFERENCES core.Company (Id),
    AllocationDate         date              NOT NULL,
    Status                 tinyint           NOT NULL CONSTRAINT DF_AnalyticAllocation_Status DEFAULT (3)
                                             CONSTRAINT CK_AnalyticAllocation_Status CHECK (Status IN (3, 8)),
    Notes                  nvarchar(500)     NULL,
    ReversalDate           date              NULL,
    ReversalReason         nvarchar(500)     NULL,
    CreatedAt              datetime2(3)      NOT NULL CONSTRAINT DF_AnalyticAllocation_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy              int               NOT NULL,
    ModifiedAt             datetime2(3)      NULL,
    ModifiedBy             int               NULL,
    RowVersion             rowversion        NOT NULL,
    CONSTRAINT CK_AnalyticAllocation_Reversal CHECK (Status = 3 OR (ReversalDate IS NOT NULL AND ReversalReason IS NOT NULL))
);
CREATE INDEX IX_AnalyticAllocation_Company ON fa.AnalyticAllocation (CompanyId, Status, AllocationDate);
GO

CREATE TABLE fa.AnalyticAllocationLine (
    Id                       bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AnalyticAllocationLine PRIMARY KEY,
    AnalyticAllocationId     bigint            NOT NULL CONSTRAINT FK_AnalyticAllocationLine_Allocation REFERENCES fa.AnalyticAllocation (Id),
    LineNumber               int               NOT NULL,
    AssetId                  bigint            NOT NULL CONSTRAINT FK_AnalyticAllocationLine_Asset REFERENCES fa.Asset (Id),
    AccountAnalytic          nvarchar(100)     NOT NULL,
    GrossValue               decimal(19,4)     NOT NULL,
    AccumulatedDepreciation  decimal(19,4)     NOT NULL,
    Impairment               decimal(19,4)     NOT NULL
);
CREATE UNIQUE INDEX UX_AnalyticAllocationLine_Allocation_Asset ON fa.AnalyticAllocationLine (AnalyticAllocationId, AssetId);
CREATE INDEX IX_AnalyticAllocationLine_Asset ON fa.AnalyticAllocationLine (AssetId);
GO
