-- R248: cheile straine care cer index (SQL-16a): cele dintre documente, cele spre randuri care se sterg si cele dupa care procedurile ajung la randuri.
-- Cheile spre nomenclatoarele care nu se sterg raman fara index; lista lor e in ForeignKeyIndexTests.
-- Chei dintre documente si inregistrarile lor.
CREATE INDEX IX_CommissionStatementLine_InvoiceId ON sales.CommissionStatementLine (InvoiceId);
CREATE INDEX IX_CustomerReturn_CreditNoteId ON sales.CustomerReturn (CreditNoteId) WHERE CreditNoteId IS NOT NULL;
CREATE INDEX IX_DeliveryOrder_DeliveryPlanId ON sales.DeliveryOrder (DeliveryPlanId) WHERE DeliveryPlanId IS NOT NULL;
CREATE INDEX IX_PriceListLine_PriceChangeId ON sales.PriceListLine (PriceChangeId) WHERE PriceChangeId IS NOT NULL;
CREATE INDEX IX_RebateSettlement_CreditNoteId ON sales.RebateSettlement (CreditNoteId) WHERE CreditNoteId IS NOT NULL;
CREATE INDEX IX_SalesDeliveryNoteLot_ReversalOfLotId ON sales.SalesDeliveryNoteLot (ReversalOfLotId) WHERE ReversalOfLotId IS NOT NULL;
CREATE INDEX IX_SalesDeliveryNote_DeliveryPlanStopId ON sales.SalesDeliveryNote (DeliveryPlanStopId) WHERE DeliveryPlanStopId IS NOT NULL;
CREATE INDEX IX_SalesFactLine_AdjustmentOfLineId ON sales.SalesFactLine (AdjustmentOfLineId) WHERE AdjustmentOfLineId IS NOT NULL;
CREATE INDEX IX_SalesFactLine_InvoiceLineId ON sales.SalesFactLine (InvoiceLineId);
CREATE INDEX IX_SalesInvoiceLine_BillingPlanLineId ON sales.SalesInvoiceLine (BillingPlanLineId) WHERE BillingPlanLineId IS NOT NULL;
CREATE INDEX IX_SalesInvoiceLine_ConsignmentReportLineId ON sales.SalesInvoiceLine (ConsignmentReportLineId) WHERE ConsignmentReportLineId IS NOT NULL;
CREATE INDEX IX_SalesInvoice_RebateSettlementId ON sales.SalesInvoice (RebateSettlementId) WHERE RebateSettlementId IS NOT NULL;
CREATE INDEX IX_SalesOrder_ApprovalSourceQuoteId ON sales.SalesOrder (ApprovalSourceQuoteId) WHERE ApprovalSourceQuoteId IS NOT NULL;
CREATE INDEX IX_SalesOrder_ImportMessageId ON sales.SalesOrder (ImportMessageId) WHERE ImportMessageId IS NOT NULL;
CREATE INDEX IX_SalesProformaPayment_ProformaId ON sales.SalesProformaPayment (ProformaId);
CREATE INDEX IX_SalesProforma_SalesQuoteId ON sales.SalesProforma (SalesQuoteId) WHERE SalesQuoteId IS NOT NULL;
CREATE INDEX IX_SalesQuoteLine_ParentLineId ON sales.SalesQuoteLine (ParentLineId) WHERE ParentLineId IS NOT NULL;
-- Chei spre randuri care se sterg: variante, atasamente, roluri.
CREATE INDEX IX_BillingPlanLine_ItemVariantId ON sales.BillingPlanLine (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_ConsignmentReportLine_ItemVariantId ON sales.ConsignmentReportLine (ItemVariantId);
CREATE INDEX IX_DeliveryOrderLine_ItemVariantId ON sales.DeliveryOrderLine (ItemVariantId);
CREATE INDEX IX_DiscountRuleRole_RoleId ON sales.DiscountRuleRole (RoleId);
CREATE INDEX IX_PriceChangeLine_ItemVariantId ON sales.PriceChangeLine (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_SalesApprovalRule_RoleId ON sales.SalesApprovalRule (RoleId);
CREATE INDEX IX_SalesDeliveryNote_PodAttachmentId ON sales.SalesDeliveryNote (PodAttachmentId) WHERE PodAttachmentId IS NOT NULL;
CREATE INDEX IX_SalesDocumentSend_AttachmentId ON sales.SalesDocumentSend (AttachmentId) WHERE AttachmentId IS NOT NULL;
CREATE INDEX IX_SalesFactLine_CompanyId_ItemVariantId ON sales.SalesFactLine (CompanyId, ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_SalesOrderImportLine_ItemVariantId ON sales.SalesOrderImportLine (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_SalesOrderImport_AttachmentId ON sales.SalesOrderImport (AttachmentId) WHERE AttachmentId IS NOT NULL;
CREATE INDEX IX_SalesQuote_AcceptanceAttachmentId ON sales.SalesQuote (AcceptanceAttachmentId) WHERE AcceptanceAttachmentId IS NOT NULL;
-- Chei spre nomenclatoare dupa care procedurile ajung la randuri (folosiri, partener).
CREATE INDEX IX_AgentPortfolio_CompanyId_PartnerId ON sales.AgentPortfolio (CompanyId, PartnerId) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_AgentPortfolio_CustomerGroupId ON sales.AgentPortfolio (CustomerGroupId) WHERE CustomerGroupId IS NOT NULL;
CREATE INDEX IX_AgentPortfolio_SalesZoneId ON sales.AgentPortfolio (SalesZoneId) WHERE SalesZoneId IS NOT NULL;
CREATE INDEX IX_AgentPortfolio_SubstituteAgentId ON sales.AgentPortfolio (SubstituteAgentId) WHERE SubstituteAgentId IS NOT NULL;
CREATE INDEX IX_BillingPlanLine_VatRateId ON sales.BillingPlanLine (VatRateId);
CREATE INDEX IX_CommissionStatement_SchemeId ON sales.CommissionStatement (SchemeId);
CREATE INDEX IX_CustomerDeliveryPoint_SalesZoneId ON sales.CustomerDeliveryPoint (SalesZoneId) WHERE SalesZoneId IS NOT NULL;
CREATE INDEX IX_CustomerDeliveryPoint_ShippingMethodId ON sales.CustomerDeliveryPoint (ShippingMethodId) WHERE ShippingMethodId IS NOT NULL;
CREATE INDEX IX_CustomerGroup_PriceListId ON sales.CustomerGroup (PriceListId) WHERE PriceListId IS NOT NULL;
CREATE INDEX IX_CustomerReturnLine_VatRateId ON sales.CustomerReturnLine (VatRateId);
CREATE INDEX IX_CustomerTerms_CompanyId_PaymentScheduleTemplateId ON sales.CustomerTerms (CompanyId, PaymentScheduleTemplateId) WHERE PaymentScheduleTemplateId IS NOT NULL;
CREATE INDEX IX_CustomerTerms_PriceListId ON sales.CustomerTerms (PriceListId) WHERE PriceListId IS NOT NULL;
CREATE INDEX IX_CustomerTerms_SalesChannelId ON sales.CustomerTerms (SalesChannelId) WHERE SalesChannelId IS NOT NULL;
CREATE INDEX IX_CustomerTerms_SalesZoneId ON sales.CustomerTerms (SalesZoneId) WHERE SalesZoneId IS NOT NULL;
CREATE INDEX IX_CustomerTerms_ShippingMethodId ON sales.CustomerTerms (ShippingMethodId) WHERE ShippingMethodId IS NOT NULL;
CREATE INDEX IX_DeliveryOrder_TransactionTypeId ON sales.DeliveryOrder (TransactionTypeId);
CREATE INDEX IX_ExceptionLog_CompanyId_PartnerId_OccurredAt ON sales.ExceptionLog (CompanyId, PartnerId, OccurredAt) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_PriceChange_RoundingRuleId ON sales.PriceChange (RoundingRuleId) WHERE RoundingRuleId IS NOT NULL;
CREATE INDEX IX_PriceChange_SourcePriceListId ON sales.PriceChange (SourcePriceListId) WHERE SourcePriceListId IS NOT NULL;
CREATE INDEX IX_PriceList_CompanyId_PartnerId ON sales.PriceList (CompanyId, PartnerId) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_PriceList_ParentPriceListId ON sales.PriceList (ParentPriceListId) WHERE ParentPriceListId IS NOT NULL;
CREATE INDEX IX_PriceList_RoundingRuleId ON sales.PriceList (RoundingRuleId) WHERE RoundingRuleId IS NOT NULL;
CREATE INDEX IX_RebateSettlementVat_VatRateId ON sales.RebateSettlementVat (VatRateId);
CREATE INDEX IX_SalesDeliveryNoteLine_VatRateId ON sales.SalesDeliveryNoteLine (VatRateId);
CREATE INDEX IX_SalesDeliveryNote_TransactionTypeId ON sales.SalesDeliveryNote (TransactionTypeId);
CREATE INDEX IX_SalesFactLine_CompanyId_AgentId_PeriodMonth ON sales.SalesFactLine (CompanyId, AgentId, PeriodMonth) WHERE AgentId IS NOT NULL;
CREATE INDEX IX_SalesFactLine_CompanyId_PartnerId_DocDate ON sales.SalesFactLine (CompanyId, PartnerId, DocDate);
CREATE INDEX IX_SalesInvoiceLine_VatRateId ON sales.SalesInvoiceLine (VatRateId);
CREATE INDEX IX_SalesInvoice_TransactionTypeId ON sales.SalesInvoice (TransactionTypeId);
CREATE INDEX IX_SalesOrderLine_VatRateId ON sales.SalesOrderLine (VatRateId) WHERE VatRateId IS NOT NULL;
CREATE INDEX IX_SalesOrder_TransactionTypeId ON sales.SalesOrder (TransactionTypeId);
CREATE INDEX IX_SalesProformaLine_VatRateId ON sales.SalesProformaLine (VatRateId) WHERE VatRateId IS NOT NULL;
CREATE INDEX IX_SalesQuoteLine_VatRateId ON sales.SalesQuoteLine (VatRateId) WHERE VatRateId IS NOT NULL;
CREATE INDEX IX_SalesQuote_TransactionTypeId ON sales.SalesQuote (TransactionTypeId);
GO
