-- 02.01 (N5.4, unificarea partenerilor): indecsi pe coloanele de partener filtrate de consumatorul PartenerUnificat care nu aveau un index care sa
-- inceapa cu ele (SQL: cheile straine indexate). Fara ei, actualizarile din tranzactia consumatorului ar scana tabela si ar tine blocarile pana la
-- commit. Cele cu index (CompanyId, PartnerId, ...) sunt cautate prin filtrul pe firme din procedura.
CREATE INDEX IX_SalesOrder_Payer ON sales.SalesOrder (PayerPartnerId, [Status]) WHERE PayerPartnerId IS NOT NULL;
CREATE INDEX IX_SDN_PartnerStatus ON sales.SalesDeliveryNote (PartnerId, [Status]);
CREATE INDEX IX_SDN_Payer ON sales.SalesDeliveryNote (PayerPartnerId, [Status]) WHERE PayerPartnerId IS NOT NULL;
CREATE INDEX IX_SDN_Carrier ON sales.SalesDeliveryNote (CarrierPartnerId, [Status]) WHERE CarrierPartnerId IS NOT NULL;
CREATE INDEX IX_SI_Payer ON sales.SalesInvoice (PayerPartnerId, [Status]) WHERE PayerPartnerId IS NOT NULL;
CREATE INDEX IX_DeliveryOrderLine_Partner ON sales.DeliveryOrderLine (PartnerId) INCLUDE (DeliveryOrderId);
CREATE INDEX IX_DeliveryPlanStop_Partner ON sales.DeliveryPlanStop (PartnerId) INCLUDE (PlanId);
CREATE INDEX IX_DeliveryPlan_Carrier ON sales.DeliveryPlan (CarrierPartnerId, [Status]) WHERE CarrierPartnerId IS NOT NULL;
CREATE INDEX IX_OrderImportProfile_Partner ON sales.OrderImportProfile (PartnerId);
CREATE INDEX IX_RebateAgreement_Partner ON sales.RebateAgreement (PartnerId, [Status]);
GO
