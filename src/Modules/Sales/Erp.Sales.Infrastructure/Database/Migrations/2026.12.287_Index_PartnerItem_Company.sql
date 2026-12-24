-- R151: indecsii care incepeau cu partenerul sau articolul incep cu CompanyId (SQL-16c), iar procedurile de unificare ii cauta cu filtrul pe firme.
CREATE INDEX IX_DeliveryPlan_Carrier ON sales.DeliveryPlan (CompanyId, CarrierPartnerId, [Status]) WHERE CarrierPartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_DiscountRule_FreeVariant ON sales.DiscountRule (CompanyId, FreeItemVariantId) WHERE FreeItemVariantId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_OrderImportProfile_Partner ON sales.OrderImportProfile (CompanyId, PartnerId) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_RebateAgreement_Partner ON sales.RebateAgreement (CompanyId, PartnerId, [Status]) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_SDN_Carrier ON sales.SalesDeliveryNote (CompanyId, CarrierPartnerId, [Status]) WHERE CarrierPartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_SDN_PartnerStatus ON sales.SalesDeliveryNote (CompanyId, PartnerId, [Status]) WITH (DROP_EXISTING = ON);
CREATE INDEX IX_SDN_Payer ON sales.SalesDeliveryNote (CompanyId, PayerPartnerId, [Status]) WHERE PayerPartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_SI_Payer ON sales.SalesInvoice (CompanyId, PayerPartnerId, [Status]) WHERE PayerPartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_SalesOrder_Payer ON sales.SalesOrder (CompanyId, PayerPartnerId, [Status]) WHERE PayerPartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
GO
