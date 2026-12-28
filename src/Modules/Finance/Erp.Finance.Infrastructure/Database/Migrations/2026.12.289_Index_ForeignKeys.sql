-- R248: cheile straine care cer index (SQL-16a): cele dintre documente, cele spre randuri care se sterg si cele dupa care procedurile ajung la randuri.
-- Cheile spre nomenclatoarele care nu se sterg raman fara index; lista lor e in ForeignKeyIndexTests.
-- Chei dintre documente si inregistrarile lor.
CREATE INDEX IX_Allocation_CommercialPaperId ON fin.Allocation (CommercialPaperId) WHERE CommercialPaperId IS NOT NULL;
CREATE INDEX IX_Allocation_CompensationId ON fin.Allocation (CompensationId) WHERE CompensationId IS NOT NULL;
CREATE INDEX IX_Allocation_WriteOffId ON fin.Allocation (WriteOffId) WHERE WriteOffId IS NOT NULL;
CREATE INDEX IX_BalanceConfirmation_EmailMessageId ON fin.BalanceConfirmation (EmailMessageId) WHERE EmailMessageId IS NOT NULL;
CREATE INDEX IX_BankStatementLinePart_CardSettlementExpectedId ON fin.BankStatementLinePart (CardSettlementExpectedId) WHERE CardSettlementExpectedId IS NOT NULL;
CREATE INDEX IX_BankStatement_BankStatementFileId ON fin.BankStatement (BankStatementFileId) WHERE BankStatementFileId IS NOT NULL;
CREATE INDEX IX_CardSettlementExpected_BankStatementLineId ON fin.CardSettlementExpected (BankStatementLineId) WHERE BankStatementLineId IS NOT NULL;
CREATE INDEX IX_CashAdvance_GrantedByCashDocumentId ON fin.CashAdvance (GrantedByCashDocumentId) WHERE GrantedByCashDocumentId IS NOT NULL;
CREATE INDEX IX_CashDocument_ExpenseReportId ON fin.CashDocument (ExpenseReportId) WHERE ExpenseReportId IS NOT NULL;
CREATE INDEX IX_CashDocument_ReversedById ON fin.CashDocument (ReversedById) WHERE ReversedById IS NOT NULL;
CREATE INDEX IX_CashLimitCheck_CashDocumentId ON fin.CashLimitCheck (CashDocumentId) WHERE CashDocumentId IS NOT NULL;
CREATE INDEX IX_CommercialPaperEvent_BankStatementLineId ON fin.CommercialPaperEvent (BankStatementLineId) WHERE BankStatementLineId IS NOT NULL;
CREATE INDEX IX_CommercialPaper_OpenItemId ON fin.CommercialPaper (OpenItemId) WHERE OpenItemId IS NOT NULL;
CREATE INDEX IX_ExpenseReport_CashAdvanceId ON fin.ExpenseReport (CashAdvanceId) WHERE CashAdvanceId IS NOT NULL;
CREATE INDEX IX_ExpenseReport_SettlementCashDocumentId ON fin.ExpenseReport (SettlementCashDocumentId) WHERE SettlementCashDocumentId IS NOT NULL;
CREATE INDEX IX_FxDifference_OpenItemId ON fin.FxDifference (OpenItemId) WHERE OpenItemId IS NOT NULL;
CREATE INDEX IX_FxDifference_RevaluationRunId ON fin.FxDifference (RevaluationRunId) WHERE RevaluationRunId IS NOT NULL;
CREATE INDEX IX_FxDifference_ReversalOfId ON fin.FxDifference (ReversalOfId) WHERE ReversalOfId IS NOT NULL;
CREATE INDEX IX_FxRevaluationCorrection_AppliedInRunId ON fin.FxRevaluationCorrection (AppliedInRunId) WHERE AppliedInRunId IS NOT NULL;
CREATE INDEX IX_FxRevaluationCorrection_OpenItemId ON fin.FxRevaluationCorrection (OpenItemId);
CREATE INDEX IX_FxRevaluationCorrection_ReversalOfId ON fin.FxRevaluationCorrection (ReversalOfId) WHERE ReversalOfId IS NOT NULL;
CREATE INDEX IX_FxRevaluationCorrection_RunId ON fin.FxRevaluationCorrection (RunId);
CREATE INDEX IX_FxRevaluationLine_CommercialPaperId ON fin.FxRevaluationLine (CommercialPaperId) WHERE CommercialPaperId IS NOT NULL;
CREATE INDEX IX_FxRevaluationLine_CorrectedRunId ON fin.FxRevaluationLine (CorrectedRunId) WHERE CorrectedRunId IS NOT NULL;
CREATE INDEX IX_FxRevaluationLine_CorrectionId ON fin.FxRevaluationLine (CorrectionId) WHERE CorrectionId IS NOT NULL;
CREATE INDEX IX_MatchSuggestion_PaymentOrderId ON fin.MatchSuggestion (PaymentOrderId) WHERE PaymentOrderId IS NOT NULL;
CREATE INDEX IX_MatchingRule_CreatedFromLineId ON fin.MatchingRule (CreatedFromLineId) WHERE CreatedFromLineId IS NOT NULL;
CREATE INDEX IX_OpenItem_LastRevaluationRunId ON fin.OpenItem (LastRevaluationRunId) WHERE LastRevaluationRunId IS NOT NULL;
CREATE INDEX IX_PaymentOrder_BankStatementLineId ON fin.PaymentOrder (BankStatementLineId) WHERE BankStatementLineId IS NOT NULL;
CREATE INDEX IX_PaymentOrder_ReversalOfId ON fin.PaymentOrder (ReversalOfId) WHERE ReversalOfId IS NOT NULL;
CREATE INDEX IX_PaymentProposalLine_OpenItemId ON fin.PaymentProposalLine (OpenItemId);
CREATE INDEX IX_PaymentProposalLine_PaymentOrderId ON fin.PaymentProposalLine (PaymentOrderId) WHERE PaymentOrderId IS NOT NULL;
CREATE INDEX IX_ProfitTaxComputation_EntryId ON fin.ProfitTaxComputation (EntryId) WHERE EntryId IS NOT NULL;
CREATE INDEX IX_WriteOff_WriteOffOpenItemId ON fin.WriteOff (WriteOffOpenItemId) WHERE WriteOffOpenItemId IS NOT NULL;
-- Chei spre randuri care se sterg: variante, atasamente, roluri.
CREATE INDEX IX_BalanceConfirmation_GeneratedAttachmentId ON fin.BalanceConfirmation (GeneratedAttachmentId) WHERE GeneratedAttachmentId IS NOT NULL;
CREATE INDEX IX_BalanceConfirmation_ResponseAttachmentId ON fin.BalanceConfirmation (ResponseAttachmentId) WHERE ResponseAttachmentId IS NOT NULL;
CREATE INDEX IX_Compensation_SignedAttachmentId ON fin.Compensation (SignedAttachmentId) WHERE SignedAttachmentId IS NOT NULL;
CREATE INDEX IX_PaymentApprovalRule_ApproverRoleId ON fin.PaymentApprovalRule (ApproverRoleId);
-- Chei spre nomenclatoare dupa care procedurile ajung la randuri (folosiri, partener).
CREATE INDEX IX_FxDifference_CompanyId_PartnerId_DifferenceDate ON fin.FxDifference (CompanyId, PartnerId, DifferenceDate) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_PaymentProposalLine_TreasuryAccountId ON fin.PaymentProposalLine (TreasuryAccountId);
CREATE INDEX IX_TreasuryAccount_CompanyId_BankFormatProfileId ON fin.TreasuryAccount (CompanyId, BankFormatProfileId) WHERE BankFormatProfileId IS NOT NULL;
GO
