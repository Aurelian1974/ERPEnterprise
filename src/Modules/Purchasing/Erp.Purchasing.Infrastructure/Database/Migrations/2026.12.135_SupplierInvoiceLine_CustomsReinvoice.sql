-- Felul 6 al liniei de factura de furnizor (02.04 A6 4.3, decizia 6): taxele vamale refacturate de comisionar. Linia fara TVA muta datoria de la vama la comisionar
-- („446 = 401”) si nu intra in costul marfii, deja adus de DVI.
ALTER TABLE purch.SupplierInvoiceLine DROP CONSTRAINT CK_SupplierInvoiceLine_Kind;
ALTER TABLE purch.SupplierInvoiceLine ADD CONSTRAINT CK_SupplierInvoiceLine_Kind CHECK (LineKind BETWEEN 1 AND 6);
