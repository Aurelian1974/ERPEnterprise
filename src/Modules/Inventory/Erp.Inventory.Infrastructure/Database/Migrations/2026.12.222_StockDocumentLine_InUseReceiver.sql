-- Primitorul obiectelor de inventar pe linia bonului de consum (02.05 S2, 02.15 M6 3.1; pasul M6.2): persoana si locatia carora li se dau in folosinta.
-- La validarea bonului, Mijloacele fixe creeaza darea in folosinta OBF-BC prin portul IInUseIssuePort (Stocuri.Contracts), in aceeasi tranzactie.
ALTER TABLE inv.StockDocumentLine ADD
    EmployeeId int NULL CONSTRAINT FK_StockDocumentLine_Employee REFERENCES core.Employee (Id),
    LocationId int NULL CONSTRAINT FK_StockDocumentLine_Location REFERENCES core.Location (Id);
GO

CREATE INDEX IX_StockDocumentLine_Employee ON inv.StockDocumentLine (EmployeeId) WHERE EmployeeId IS NOT NULL;
CREATE INDEX IX_StockDocumentLine_Location ON inv.StockDocumentLine (LocationId) WHERE LocationId IS NOT NULL;
GO

-- Un tip definit de utilizator nu se poate schimba cat e folosit: procedura care il primeste se reface din scriptul ei.
IF OBJECT_ID('inv.usp_StockDocument_Save', 'P') IS NOT NULL
    DROP PROCEDURE inv.usp_StockDocument_Save;
GO

DROP TYPE inv.tt_StockDocumentLine;
GO

CREATE TYPE inv.tt_StockDocumentLine AS TABLE (
    LineNumber       int            NOT NULL PRIMARY KEY,
    ItemVariantId    int            NOT NULL,
    UomId            int            NULL,
    Qty              decimal(19,6)  NOT NULL,
    UomFactor        decimal(19,6)  NOT NULL,
    UnitCost         decimal(19,6)  NULL,
    FromDepotId      int            NULL,
    FromWarehouseId  int            NULL,
    ToDepotId        int            NULL,
    ToWarehouseId    int            NULL,
    CostCenterId     int            NULL,
    ProjectId        int            NULL,
    NewLotCode       nvarchar(40)   NULL,
    ExpiryDate       date           NULL,
    ConfirmNewExpiry bit            NOT NULL,
    EmployeeId       int            NULL,
    LocationId       int            NULL
);
GO
