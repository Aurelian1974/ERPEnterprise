-- R151: indecsii care incepeau cu partenerul sau articolul incep cu CompanyId (SQL-16c), iar procedurile de unificare ii cauta cu filtrul pe firme.
CREATE INDEX IX_CostSplitTemplate_Partner ON purch.CostSplitTemplate (CompanyId, PartnerId) WHERE PartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_GoodsReceipt_Partner ON purch.GoodsReceipt (CompanyId, PartnerId, ReceiptDate) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_ImportCustomsDeclaration_Broker ON purch.ImportCustomsDeclaration (CompanyId, BrokerPartnerId, [Status]) WHERE BrokerPartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_ImportCustomsDeclaration_Partner ON purch.ImportCustomsDeclaration (CompanyId, PartnerId, [Status]) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_ImportShipment_Partner ON purch.ImportShipment (CompanyId, PartnerId, [Status]) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_PurchaseOrder_Partner ON purch.PurchaseOrder (CompanyId, PartnerId, [Status]) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_SupplierDeliveryNote_Carrier ON purch.SupplierDeliveryNote (CompanyId, CarrierPartnerId, [Status]) WHERE CarrierPartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_SupplierInvoice_Partner ON purch.SupplierInvoice (CompanyId, PartnerId, DocumentDate) WITH (DROP_EXISTING = ON);
-- Fara filtrul IsActive = 1: unificarea partenerilor si lista regulilor cauta si regulile inactive (SQL-16b).
CREATE INDEX IX_SupplierItemMatchRule_Partner ON purch.SupplierItemMatchRule (CompanyId, PartnerId, Priority) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_SupplierItemMatchRule_Variant ON purch.SupplierItemMatchRule (CompanyId, ItemVariantId) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_SupplierReturn_Partner ON purch.SupplierReturn (CompanyId, PartnerId, [Status]) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_ViesCheck_Partner ON purch.ViesCheck (CompanyId, PartnerId, CheckedAt DESC) INCLUDE (IsValid, RequestDate) WITH (DROP_EXISTING = ON);
GO
