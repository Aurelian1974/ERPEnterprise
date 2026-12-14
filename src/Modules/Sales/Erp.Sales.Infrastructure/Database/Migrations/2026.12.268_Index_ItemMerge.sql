-- 02.01 (N5.5, unificarea articolelor): indecsi pe coloanele de varianta/articol filtrate de consumatorul ArticolUnificat care nu aveau un index care
-- sa inceapa cu ele (SQL: cheile straine indexate); fara ei, actualizarile din tranzactia consumatorului ar scana liniile.
CREATE INDEX IX_SalesProformaLine_Variant ON sales.SalesProformaLine (ItemVariantId) INCLUDE (ProformaId);
CREATE INDEX IX_SDNL_Variant ON sales.SalesDeliveryNoteLine (ItemVariantId) INCLUDE (DeliveryNoteId);
CREATE INDEX IX_SIL_Variant ON sales.SalesInvoiceLine (ItemVariantId) INCLUDE (InvoiceId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_DiscountRule_FreeVariant ON sales.DiscountRule (FreeItemVariantId) WHERE FreeItemVariantId IS NOT NULL;
GO
