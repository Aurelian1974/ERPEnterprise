-- 02.01 (N5.5, unificarea articolelor): indecsi pe coloanele de varianta/articol filtrate de consumatorul ArticolUnificat care nu aveau un index care
-- sa inceapa cu ele (SQL: cheile straine indexate); fara ei, actualizarile din tranzactia consumatorului ar scana liniile.
CREATE INDEX IX_SupplierReturnLine_Variant ON purch.SupplierReturnLine (ItemVariantId) INCLUDE (ReturnId);
CREATE INDEX IX_RfqLine_Variant ON purch.RfqLine (ItemVariantId) INCLUDE (RfqId);
CREATE INDEX IX_SupplierQuotationLine_Variant ON purch.SupplierQuotationLine (ItemVariantId) INCLUDE (QuotationId);
CREATE INDEX IX_SupplierItemMatchRule_Variant ON purch.SupplierItemMatchRule (ItemVariantId);
CREATE INDEX IX_SupplierUomMap_Variant ON purch.SupplierUomMap (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
GO
