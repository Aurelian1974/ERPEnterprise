-- Achizitii A5.3 (A5 4.9): factura de avans tine minte comanda ei (AdvanceOrderId), iar linia de regularizare de pe factura finala tine minte factura de avans
-- regularizata (AdvanceInvoiceId), ca avansul regularizat sa nu depaseasca avansul facturat (53412).
ALTER TABLE purch.SupplierInvoice ADD
    AdvanceOrderId bigint NULL CONSTRAINT FK_SupplierInvoice_AdvanceOrder REFERENCES purch.PurchaseOrder (Id);
GO
ALTER TABLE purch.SupplierInvoiceLine ADD
    AdvanceInvoiceId bigint NULL CONSTRAINT FK_SupplierInvoiceLine_AdvanceInvoice REFERENCES purch.SupplierInvoice (Id);
GO
CREATE INDEX IX_SupplierInvoice_AdvanceOrder ON purch.SupplierInvoice (AdvanceOrderId) WHERE AdvanceOrderId IS NOT NULL;
CREATE INDEX IX_SupplierInvoiceLine_AdvanceInvoice ON purch.SupplierInvoiceLine (AdvanceInvoiceId) WHERE AdvanceInvoiceId IS NOT NULL;
GO

-- Factura stornata intern (starea 4) nu mai opreste reinregistrarea aceluiasi numar al furnizorului (A5 4.11, A5-A12).
DROP INDEX UX_SupplierInvoice_SupplierDoc ON purch.SupplierInvoice;
GO
CREATE UNIQUE INDEX UX_SupplierInvoice_SupplierDoc ON purch.SupplierInvoice (CompanyId, PartnerId, SupplierDocKey, DocKind, FiscalYear)
    WHERE [Status] <> 9 AND [Status] <> 4 AND IsInternalReversal = 0;
GO
