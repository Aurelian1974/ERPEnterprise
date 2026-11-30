-- Casa poate apartine firmei, unui punct de lucru sau unei locatii (F1 3.1, corectat pe 30.11.2026): punctul de lucru nu mai e obligatoriu
-- pentru case, iar locatia (core.Location) e optionala. Cand exista locatia, punctul de lucru al casei este cel al locatiei (fin.usp_TreasuryAccount_Save).
ALTER TABLE fin.TreasuryAccount DROP CONSTRAINT CK_TreasuryAccount_CashBranch;
GO

ALTER TABLE fin.TreasuryAccount ADD LocationId int NULL;
GO

ALTER TABLE fin.TreasuryAccount ADD CONSTRAINT FK_TreasuryAccount_Location FOREIGN KEY (LocationId, CompanyId) REFERENCES core.Location (Id, CompanyId);
CREATE INDEX IX_TreasuryAccount_LocationId ON fin.TreasuryAccount (LocationId) WHERE LocationId IS NOT NULL;
GO
