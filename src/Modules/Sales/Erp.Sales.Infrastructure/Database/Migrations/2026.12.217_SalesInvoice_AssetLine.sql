-- 02.03 V5 si 02.15 M5 (pasul M5.3): linia facturii FV-MF e legata de o fisa de mijloc fix (AssetId, fara cheie straina: fisa e a Mijloacelor fixe),
-- cu numarul de inventar copiat la salvare pentru afisare si tiparire. O fisa e pe cel mult o linie a facturii.
ALTER TABLE sales.SalesInvoiceLine ADD
    AssetId               bigint            NULL,
    AssetInventoryNumber  nvarchar(30)      NULL;
GO

ALTER TABLE sales.SalesInvoiceLine ADD CONSTRAINT CK_SIL_Asset CHECK ((AssetId IS NULL AND AssetInventoryNumber IS NULL) OR (AssetId IS NOT NULL AND AssetInventoryNumber IS NOT NULL));
CREATE UNIQUE INDEX UX_SIL_Invoice_Asset ON sales.SalesInvoiceLine (InvoiceId, AssetId) WHERE AssetId IS NOT NULL;
CREATE INDEX IX_SIL_Asset ON sales.SalesInvoiceLine (AssetId) INCLUDE (InvoiceId) WHERE AssetId IS NOT NULL;
GO
