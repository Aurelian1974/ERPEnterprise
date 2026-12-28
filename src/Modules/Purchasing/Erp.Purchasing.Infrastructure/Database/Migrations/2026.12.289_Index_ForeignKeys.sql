-- R248: cheile straine care cer index (SQL-16a): cele dintre documente, cele spre randuri care se sterg si cele dupa care procedurile ajung la randuri.
-- Cheile spre nomenclatoarele care nu se sterg raman fara index; lista lor e in ForeignKeyIndexTests.
-- Chei dintre documente si inregistrarile lor.
CREATE INDEX IX_EInvoiceInboxItem_InvoiceId ON purch.EInvoiceInboxItem (InvoiceId) WHERE InvoiceId IS NOT NULL;
CREATE INDEX IX_ImportCustomsDeclarationSource_DeclarationId ON purch.ImportCustomsDeclarationSource (DeclarationId);
CREATE INDEX IX_ImportCustomsDeclarationSource_InvoiceId ON purch.ImportCustomsDeclarationSource (InvoiceId);
CREATE INDEX IX_ImportCustomsDeclaration_ReversalOfId ON purch.ImportCustomsDeclaration (ReversalOfId) WHERE ReversalOfId IS NOT NULL;
CREATE INDEX IX_ImportShipmentExpectedCost_InvoiceId ON purch.ImportShipmentExpectedCost (InvoiceId) WHERE InvoiceId IS NOT NULL;
CREATE INDEX IX_ImportShipmentExpectedCost_ShipmentId ON purch.ImportShipmentExpectedCost (ShipmentId);
CREATE INDEX IX_LandedCostAllocationTarget_ReceiptLineId ON purch.LandedCostAllocationTarget (ReceiptLineId);
CREATE INDEX IX_LandedCostConsumption_ReceiptId ON purch.LandedCostConsumption (ReceiptId) WHERE ReceiptId IS NOT NULL;
CREATE INDEX IX_PurchaseNeedLineSource_RequestLineId ON purch.PurchaseNeedLineSource (RequestLineId);
CREATE INDEX IX_PurchaseOrderConfirmation_LineId ON purch.PurchaseOrderConfirmation (LineId);
CREATE INDEX IX_PurchaseOrderLine_PriceListLineId ON purch.PurchaseOrderLine (PriceListLineId) WHERE PriceListLineId IS NOT NULL;
CREATE INDEX IX_ReceiptReportMember_ReportId ON purch.ReceiptReportMember (ReportId);
CREATE INDEX IX_RfqAward_BestQuotationLineId ON purch.RfqAward (BestQuotationLineId);
CREATE INDEX IX_RfqAward_QuotationLineId ON purch.RfqAward (QuotationLineId);
CREATE INDEX IX_RfqLine_NeedLineId ON purch.RfqLine (NeedLineId) WHERE NeedLineId IS NOT NULL;
CREATE INDEX IX_RfqSupplier_QuotationId ON purch.RfqSupplier (QuotationId) WHERE QuotationId IS NOT NULL;
CREATE INDEX IX_SupplierEvaluationAction_EvaluationId ON purch.SupplierEvaluationAction (EvaluationId);
CREATE INDEX IX_SupplierEvaluation_CampaignId ON purch.SupplierEvaluation (CampaignId) WHERE CampaignId IS NOT NULL;
CREATE INDEX IX_SupplierInvoiceMatch_OrderLineId ON purch.SupplierInvoiceMatch (OrderLineId) WHERE OrderLineId IS NOT NULL;
CREATE INDEX IX_SupplierInvoiceTrade_ViesCheckId ON purch.SupplierInvoiceTrade (ViesCheckId) WHERE ViesCheckId IS NOT NULL;
CREATE INDEX IX_SupplierInvoice_ReceiptId ON purch.SupplierInvoice (ReceiptId) WHERE ReceiptId IS NOT NULL;
CREATE INDEX IX_SupplierInvoice_ReversedInvoiceId ON purch.SupplierInvoice (ReversedInvoiceId) WHERE ReversedInvoiceId IS NOT NULL;
CREATE INDEX IX_SupplierQuotation_RfqId ON purch.SupplierQuotation (RfqId) WHERE RfqId IS NOT NULL;
-- Chei spre randuri care se sterg: variante, atasamente, roluri.
CREATE INDEX IX_EInvoiceInboxLine_ItemVariantId ON purch.EInvoiceInboxLine (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_LeadTimeProposal_CompanyId_ItemVariantId ON purch.LeadTimeProposal (CompanyId, ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_MrpDemand_CompanyId_ItemVariantId ON purch.MrpDemand (CompanyId, ItemVariantId);
CREATE INDEX IX_PurchaseApprovalRule_ApproverRoleId ON purch.PurchaseApprovalRule (ApproverRoleId) WHERE ApproverRoleId IS NOT NULL;
CREATE INDEX IX_PurchaseNeedLine_ItemVariantId ON purch.PurchaseNeedLine (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_PurchaseRequestLine_ItemVariantId ON purch.PurchaseRequestLine (ItemVariantId) WHERE ItemVariantId IS NOT NULL;
CREATE INDEX IX_PurchaseSettings_CompanyId_FreightItemVariantId ON purch.PurchaseSettings (CompanyId, FreightItemVariantId) WHERE FreightItemVariantId IS NOT NULL;
CREATE INDEX IX_SupplierDeliveryNoteLine_ItemVariantId ON purch.SupplierDeliveryNoteLine (ItemVariantId);
-- Chei spre nomenclatoare dupa care procedurile ajung la randuri (folosiri, partener).
CREATE INDEX IX_BuyerAssignment_CompanyId_PartnerId ON purch.BuyerAssignment (CompanyId, PartnerId) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_ExceptionLog_CompanyId_PartnerId_OccurredAt ON purch.ExceptionLog (CompanyId, PartnerId, OccurredAt) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_GoodsReceiptLine_VatRateId ON purch.GoodsReceiptLine (VatRateId);
CREATE INDEX IX_GoodsReceipt_TransactionTypeId ON purch.GoodsReceipt (TransactionTypeId);
CREATE INDEX IX_PurchaseOrderLine_VatRateId ON purch.PurchaseOrderLine (VatRateId);
CREATE INDEX IX_PurchaseOrder_TransactionTypeId ON purch.PurchaseOrder (TransactionTypeId);
CREATE INDEX IX_SupplierDeliveryNote_CompanyId_PartnerId_Status ON purch.SupplierDeliveryNote (CompanyId, PartnerId, Status);
CREATE INDEX IX_SupplierDeliveryNote_TransactionTypeId ON purch.SupplierDeliveryNote (TransactionTypeId);
CREATE INDEX IX_SupplierEvaluationCriterion_CriterionId ON purch.SupplierEvaluationCriterion (CriterionId);
CREATE INDEX IX_SupplierInvoiceLine_VatRateId ON purch.SupplierInvoiceLine (VatRateId);
CREATE INDEX IX_SupplierInvoiceVat_VatRateId ON purch.SupplierInvoiceVat (VatRateId);
CREATE INDEX IX_SupplierInvoice_TransactionTypeId ON purch.SupplierInvoice (TransactionTypeId);
CREATE INDEX IX_SupplierItem_PartnerId ON purch.SupplierItem (PartnerId);
CREATE INDEX IX_SupplierReturnLine_VatRateId ON purch.SupplierReturnLine (VatRateId);
CREATE INDEX IX_SupplierReturn_TransactionTypeId ON purch.SupplierReturn (TransactionTypeId);
GO
