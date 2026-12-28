-- R248: cheile straine care cer index (SQL-16a): cele dintre documente, cele spre randuri care se sterg si cele dupa care procedurile ajung la randuri.
-- Cheile spre nomenclatoarele care nu se sterg raman fara index; lista lor e in ForeignKeyIndexTests.
-- Chei dintre documente si inregistrarile lor.
CREATE INDEX IX_LotChangeLine_LotChangeId ON inv.LotChangeLine (LotChangeId);
CREATE INDEX IX_LotGenealogy_SourceMovementId ON inv.LotGenealogy (SourceMovementId);
CREATE INDEX IX_Lot_FirstReceiptMovementId ON inv.Lot (FirstReceiptMovementId) WHERE FirstReceiptMovementId IS NOT NULL;
CREATE INDEX IX_RetailPrice_RetailPriceChangeId ON inv.RetailPrice (RetailPriceChangeId) WHERE RetailPriceChangeId IS NOT NULL;
CREATE INDEX IX_StockDocumentLine_ReversedLineId ON inv.StockDocumentLine (ReversedLineId) WHERE ReversedLineId IS NOT NULL;
CREATE INDEX IX_StockDocument_RelatedDocumentId ON inv.StockDocument (RelatedDocumentId) WHERE RelatedDocumentId IS NOT NULL;
CREATE INDEX IX_StockDocument_ReversedByDocumentId ON inv.StockDocument (ReversedByDocumentId) WHERE ReversedByDocumentId IS NOT NULL;
CREATE INDEX IX_StockDocument_TransitShipmentId ON inv.StockDocument (TransitShipmentId) WHERE TransitShipmentId IS NOT NULL;
CREATE INDEX IX_StockMovement_ReversalOfId ON inv.StockMovement (ReversalOfId) WHERE ReversalOfId IS NOT NULL;
CREATE INDEX IX_WarehouseKeeper_HandoverId ON inv.WarehouseKeeper (HandoverId) WHERE HandoverId IS NOT NULL;
-- Chei spre randuri care se sterg: variante, atasamente, roluri.
CREATE INDEX IX_CostAdjustment_CompanyId_ItemVariantId ON inv.CostAdjustment (CompanyId, ItemVariantId);
CREATE INDEX IX_CostLayer_CompanyId_ItemVariantId ON inv.CostLayer (CompanyId, ItemVariantId);
CREATE INDEX IX_InventoryCountLine_ItemVariantId ON inv.InventoryCountLine (ItemVariantId);
CREATE INDEX IX_InventoryDifference_ItemVariantId ON inv.InventoryDifference (ItemVariantId);
CREATE INDEX IX_InventoryRecountRequest_ItemVariantId ON inv.InventoryRecountRequest (ItemVariantId);
CREATE INDEX IX_InventorySnapshot_ItemVariantId ON inv.InventorySnapshot (ItemVariantId);
CREATE INDEX IX_LotChangeLine_ItemVariantId ON inv.LotChangeLine (ItemVariantId);
CREATE INDEX IX_ReservationBalance_ItemVariantId ON inv.ReservationBalance (ItemVariantId);
CREATE INDEX IX_Reservation_CompanyId_ItemVariantId ON inv.Reservation (CompanyId, ItemVariantId);
CREATE INDEX IX_RetailPriceChangeLine_ItemVariantId ON inv.RetailPriceChangeLine (ItemVariantId);
CREATE INDEX IX_RetailPrice_CompanyId_ItemVariantId ON inv.RetailPrice (CompanyId, ItemVariantId);
CREATE INDEX IX_StockMovement_CompanyId_ItemVariantId ON inv.StockMovement (CompanyId, ItemVariantId);
-- Chei spre nomenclatoare dupa care procedurile ajung la randuri (folosiri, partener).
CREATE INDEX IX_Stock_DepotId ON inv.Stock (DepotId) WHERE DepotId IS NOT NULL;
CREATE INDEX IX_Stock_LotId ON inv.Stock (LotId) WHERE LotId IS NOT NULL;
GO
