-- Diferenta de valoare a unei compensari (S6 3.6) era o coloana calculata, rotunjita fix la doi bani. Devine coloana obisnuita, scrisa de
-- inv.usp_InventoryCompensation_Save si inv.usp_InventoryCount_ProposeSettlement cu zecimalele si modul de rotunjire din politica firmei
-- (NET-14, R112). Valorile perechilor existente raman cele calculate pana acum.
ALTER TABLE inv.InventoryCompensation
    ADD ValueDiffStored decimal(19,2) NOT NULL CONSTRAINT DF_InventoryCompensation_ValueDiff DEFAULT (0);
GO

UPDATE inv.InventoryCompensation SET ValueDiffStored = ValueDiff WHERE ValueDiff <> 0;
GO

ALTER TABLE inv.InventoryCompensation DROP COLUMN ValueDiff;
GO

EXEC sp_rename N'inv.InventoryCompensation.ValueDiffStored', N'ValueDiff', N'COLUMN';
GO

-- Numai minusul mai scump se imputa; corectia de lot (2) nu are diferenta de valoare.
ALTER TABLE inv.InventoryCompensation
    ADD CONSTRAINT CK_InventoryCompensation_ValueDiff CHECK (ValueDiff >= 0 AND (Kind = 1 OR ValueDiff = 0));
GO
