-- R151: indecsii care incepeau cu partenerul sau articolul incep cu CompanyId (SQL-16c), iar procedurile de unificare ii cauta cu filtrul pe firme.
-- Cei stersi fara inlocuitor sunt acoperiti de indexul unic care incepe cu (CompanyId, aceeasi coloana): UX_PartnerReservationRule_Partner, UX_PartnerShelfLifeRule.
DROP INDEX IX_PartnerReservationRule_PartnerId ON inv.PartnerReservationRule;
DROP INDEX IX_PartnerShelfLifeRule_Partner ON inv.PartnerShelfLifeRule;
CREATE INDEX IX_LandedCost_Partner ON inv.LandedCost (CompanyId, PartnerId, [Status]) WHERE PartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_Lot_Pick ON inv.Lot (CompanyId, ItemVariantId, [Status], ExpiryDate) INCLUDE (LotCode, FirstReceiptDate) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_Lot_SupplierLot ON inv.Lot (CompanyId, SupplierPartnerId, SupplierLotCode) WHERE SupplierLotCode IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_PartnerShelfLifeRule_Item ON inv.PartnerShelfLifeRule (CompanyId, ItemId) WHERE ItemId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_Recall_Supplier ON inv.Recall (CompanyId, SupplierPartnerId, [Status]) WHERE SupplierPartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_Reservation_PartnerId ON inv.Reservation (CompanyId, PartnerId) WHERE PartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_ShrinkageNorm_ItemGroupId ON inv.ShrinkageNorm (CompanyId, ItemGroupId) WHERE ItemGroupId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_ShrinkageNorm_ItemId ON inv.ShrinkageNorm (CompanyId, ItemId) WHERE ItemId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_Stock_ItemVariantId ON inv.Stock (CompanyId, ItemVariantId) INCLUDE (QtyOnHand) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_StockDocument_Partner ON inv.StockDocument (CompanyId, PartnerId, [Status]) WHERE PartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_StockMonthlyBalance_ItemVariantId ON inv.StockMonthlyBalance (CompanyId, ItemVariantId) WITH (DROP_EXISTING = ON);
GO
