-- 02.01 (N5.4, unificarea partenerilor): indecsi pe coloanele de partener filtrate de consumatorul PartenerUnificat care nu aveau un index care sa
-- inceapa cu ele (SQL: cheile straine indexate). Fara ei, actualizarile din tranzactia consumatorului ar scana tabela si ar tine blocarile pana la
-- commit. Rezervarile si regulile partenerului aveau deja indecsi pe partener.
CREATE INDEX IX_StockDocument_Partner ON inv.StockDocument (PartnerId, [Status]) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_LandedCost_Partner ON inv.LandedCost (PartnerId, [Status]) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_Recall_Supplier ON inv.Recall (SupplierPartnerId, [Status]) WHERE SupplierPartnerId IS NOT NULL;
GO
