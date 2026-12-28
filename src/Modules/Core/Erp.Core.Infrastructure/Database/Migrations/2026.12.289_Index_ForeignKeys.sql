-- R248: cheile straine care cer index (SQL-16a): cele dintre documente, cele spre randuri care se sterg si cele dupa care procedurile ajung la randuri.
-- Cheile spre nomenclatoarele care nu se sterg raman fara index; lista lor e in ForeignKeyIndexTests.
-- Chei spre randuri care se sterg: variante, atasamente, roluri.
CREATE INDEX IX_EmailMessageAttachment_AttachmentId ON core.EmailMessageAttachment (AttachmentId);
-- Chei spre nomenclatoare dupa care procedurile ajung la randuri (folosiri, partener).
CREATE INDEX IX_CompanyShareholding_HeldCompanyId ON core.CompanyShareholding (HeldCompanyId);
CREATE INDEX IX_Company_DefaultPrecisionPolicyId ON core.Company (DefaultPrecisionPolicyId);
CREATE INDEX IX_DocumentLink_TransactionTypeId ON core.DocumentLink (TransactionTypeId) INCLUDE (DestDocumentType, DestDocumentId);
CREATE INDEX IX_ItemAttributeDefinition_ValueListId ON core.ItemAttributeDefinition (ValueListId) WHERE ValueListId IS NOT NULL;
CREATE INDEX IX_ItemAttribute_AttributeId ON core.ItemAttribute (AttributeId);
CREATE INDEX IX_ItemBarcode_UomId ON core.ItemBarcode (UomId) WHERE UomId IS NOT NULL;
CREATE INDEX IX_ItemFamilyAttribute_AttributeId ON core.ItemFamilyAttribute (AttributeId);
CREATE INDEX IX_ItemUom_UomId ON core.ItemUom (UomId);
CREATE INDEX IX_Item_DefaultVatRateId ON core.Item (DefaultVatRateId);
CREATE INDEX IX_Item_UomSetId ON core.Item (UomSetId);
CREATE INDEX IX_ReportSchedule_CompanyId_OwnerUserId ON core.ReportSchedule (CompanyId, OwnerUserId);
CREATE INDEX IX_UomSetLine_UomId ON core.UomSetLine (UomId);
GO
