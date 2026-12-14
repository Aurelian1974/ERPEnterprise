-- 02.01 (N5.4, unificarea partenerilor): indecsi pe coloanele de partener filtrate de consumatorul PartenerUnificat care nu aveau un index care sa
-- inceapa cu ele (SQL: cheile straine indexate). Fara ei, actualizarile din tranzactia consumatorului ar scana tabela si ar tine blocarile pana la
-- commit. Cele cu index (CompanyId, PartnerId, ...) sunt cautate prin filtrul pe firme din procedura.
CREATE INDEX IX_SupplierDeliveryNote_Carrier ON purch.SupplierDeliveryNote (CarrierPartnerId, [Status]) WHERE CarrierPartnerId IS NOT NULL;
CREATE INDEX IX_SupplierReturn_Partner ON purch.SupplierReturn (PartnerId, [Status]);
CREATE INDEX IX_ImportCustomsDeclaration_Partner ON purch.ImportCustomsDeclaration (PartnerId, [Status]);
CREATE INDEX IX_ImportCustomsDeclaration_Broker ON purch.ImportCustomsDeclaration (BrokerPartnerId, [Status]) WHERE BrokerPartnerId IS NOT NULL;
CREATE INDEX IX_ImportShipment_Partner ON purch.ImportShipment (PartnerId, [Status]);
CREATE INDEX IX_PurchaseRequestLine_SuggestedPartner ON purch.PurchaseRequestLine (SuggestedPartnerId) INCLUDE (RequestId) WHERE SuggestedPartnerId IS NOT NULL;
CREATE INDEX IX_PurchaseNeedLine_Partner ON purch.PurchaseNeedLine (PartnerId) INCLUDE (NeedId) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_CostSplitTemplate_Partner ON purch.CostSplitTemplate (PartnerId) WHERE PartnerId IS NOT NULL;
GO
