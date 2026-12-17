-- Achizitii A6.3 (02.04, A6 4.4, 4.5; R97): alegerea facturii de cost, a DVI-ului si a NIR-urilor prin cautare pe server. Numarul se cauta fara diferenta de
-- majuscule (SQL-24); documentul furnizorului de pe NIR are aceeasi cheie normalizata ca pe factura. Cheile se cauta „contine” (LIKE cu % in fata), deci fara index
-- propriu: cautarea e restransa de firma si stare prin indecsii existenti.
ALTER TABLE purch.SupplierInvoice ADD NumberKey AS UPPER(Number) PERSISTED;
GO
ALTER TABLE purch.ImportCustomsDeclaration ADD NumberKey AS UPPER(Number) PERSISTED;
GO
ALTER TABLE purch.GoodsReceipt ADD
    NumberKey AS UPPER(Number) PERSISTED,
    SupplierDocKey AS CONVERT(nvarchar(40), UPPER(REPLACE(REPLACE(REPLACE(REPLACE(SupplierDocNo, N' ', N''), N'-', N''), N'/', N''), N'.', N''))) PERSISTED;
GO
-- NIR-urile cu stornare (ReversalOfId) nu pot primi costuri; facturile cu linii de cost de achizitie (LineKind 3) sunt putine fata de toate facturile.
CREATE INDEX IX_GoodsReceipt_ReversalOf ON purch.GoodsReceipt (CompanyId, ReversalOfId) INCLUDE ([Status]) WHERE ReversalOfId IS NOT NULL;
CREATE INDEX IX_SupplierInvoiceLine_LandedCost ON purch.SupplierInvoiceLine (InvoiceId) INCLUDE (LineKind) WHERE LineKind = 3;
GO
