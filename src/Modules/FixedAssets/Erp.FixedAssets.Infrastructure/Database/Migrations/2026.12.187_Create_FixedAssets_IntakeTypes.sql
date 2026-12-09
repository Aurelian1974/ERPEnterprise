-- 02.15 M2.2: tipurile de tabel ale ciornei intrarii (fa.usp_AssetIntake_Save, SP-05): liniile (o linie = o fisa) si regimurile fiecarei linii.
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
    Notes                  nvarchar(1000) NULL
);
GO

CREATE TYPE fa.AssetIntakeBookList AS TABLE (
    LineNumber                    smallint       NOT NULL,
    BookCode                      varchar(4)     NOT NULL,
    DepreciationProfileId         int            NOT NULL,
    UsefulLifeMonths              smallint       NOT NULL,
    LifeReasonId                  int            NULL,
    PriorDepreciationMonths       smallint       NOT NULL,
    PriorAccumulatedDepreciation  decimal(19,4)  NOT NULL,
    SalvageValue                  decimal(19,4)  NOT NULL,
    UnitsTotal                    decimal(19,4)  NULL,
    PRIMARY KEY (LineNumber, BookCode)
);
GO
