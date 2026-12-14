-- 02.01 (N5.5, unificarea articolelor): indecsi pe coloanele de varianta/articol filtrate de consumatorul ArticolUnificat care nu aveau un index care
-- sa inceapa cu ele (SQL: cheile straine indexate); fara ei, actualizarile din tranzactia consumatorului ar scana liniile.
CREATE INDEX IX_PartnerShelfLifeRule_Item ON inv.PartnerShelfLifeRule (ItemId) WHERE ItemId IS NOT NULL;
GO
