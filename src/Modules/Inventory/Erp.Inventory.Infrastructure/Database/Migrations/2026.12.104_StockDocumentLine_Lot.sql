-- Lotul si termenul (BBD) pe liniile de intrare ale documentelor de stoc (02.05, S4 3.2): codul lotului, termenul si confirmarea unui cod existent
-- cu alt termen. Intrarea rezolva lotul prin inv.usp_Lot_ResolveForMovements; dupa validare, LotId arata lotul miscarii.
ALTER TABLE inv.StockDocumentLine ADD
    NewLotCode       nvarchar(40) NULL,
    ExpiryDate       date         NULL,
    ConfirmNewExpiry bit          NOT NULL CONSTRAINT DF_StockDocumentLine_ConfirmNewExpiry DEFAULT (0);
GO

-- Un tip definit de utilizator nu se poate schimba cat e folosit: procedura care il primeste se reface din scriptul ei.
IF OBJECT_ID('inv.usp_StockDocument_Save', 'P') IS NOT NULL
    DROP PROCEDURE inv.usp_StockDocument_Save;
GO

DROP TYPE inv.tt_StockDocumentLine;
GO

CREATE TYPE inv.tt_StockDocumentLine AS TABLE (
    LineNumber          int            NOT NULL PRIMARY KEY,
    ItemVariantId   int            NOT NULL,
    UomId           int            NULL,
    Qty             decimal(19,6)  NOT NULL,
    UomFactor       decimal(19,6)  NOT NULL,
    UnitCost        decimal(19,6)  NULL,
    FromDepotId     int            NULL,
    FromWarehouseId int            NULL,
    ToDepotId       int            NULL,
    ToWarehouseId   int            NULL,
    CostCenterId    int            NULL,
    ProjectId       int            NULL,
    NewLotCode      nvarchar(40)   NULL,
    ExpiryDate      date           NULL,
    ConfirmNewExpiry bit           NOT NULL
);
GO
