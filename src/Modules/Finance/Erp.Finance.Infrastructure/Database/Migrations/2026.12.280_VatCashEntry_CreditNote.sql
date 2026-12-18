-- 02.02 (F3 3.7; Codul fiscal art. 282 alin. (10); R130): nota de credit legata de o factura cu TVA la incasare scade intai TVA-ul neexigibil al
-- facturii, iar ce il depaseste devine TVA exigibil negativ la data notei. Randul acestei parti e pe partida notei de credit si nu vine dintr-o
-- alocare, deci AllocationId devine optional. Notele de credit ale unei facturi se cauta dupa ReversalOfId, iar randurile unei alocari (desfacerea,
-- cheia straina) dupa AllocationId (SQL-16a, SQL-16c).
ALTER TABLE fin.VatCashEntry DROP CONSTRAINT FK_VatCashEntry_Allocation;
ALTER TABLE fin.VatCashEntry ALTER COLUMN AllocationId bigint NULL;
ALTER TABLE fin.VatCashEntry ADD CONSTRAINT FK_VatCashEntry_Allocation FOREIGN KEY (AllocationId) REFERENCES fin.Allocation (Id);
CREATE INDEX IX_VatCashEntry_CompanyId_AllocationId ON fin.VatCashEntry (CompanyId, AllocationId) WHERE AllocationId IS NOT NULL;
CREATE INDEX IX_OpenItem_CompanyId_ReversalOfId ON fin.OpenItem (CompanyId, ReversalOfId) WHERE ReversalOfId IS NOT NULL;
GO
