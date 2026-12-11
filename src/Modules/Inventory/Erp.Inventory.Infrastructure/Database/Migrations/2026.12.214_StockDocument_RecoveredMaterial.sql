-- Intrarea din recuperari NIR-REC (02.15 M5 3.3, pasul M5.2; 02.05 S2 3.3): documentul de stoc „RC” creat si validat de casarea unui mijloc fix, prin
-- IRecoveredMaterialIntakePort, cu miscarea RECOVERY_IN (tipul de miscare vine din seed). Contarea „3xx = 7588” (cheia RecoveredMaterialIncome).
ALTER TABLE inv.StockDocument DROP CONSTRAINT CK_StockDocument_Type;
GO

ALTER TABLE inv.StockDocument ADD CONSTRAINT CK_StockDocument_Type CHECK (DocumentType IN ('NP', 'NR', 'NI', 'ND', 'BC', 'PF', 'CI', 'CE', 'RC'));
GO
