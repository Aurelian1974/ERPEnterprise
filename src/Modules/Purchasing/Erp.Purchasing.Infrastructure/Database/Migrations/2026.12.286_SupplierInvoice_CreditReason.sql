-- Motivul notei de credit din factura (FS-FF) care crediteaza linii venite din NIR (02.04, A5 4.11; R210, livrarea 2): 1 = facturat in plus (cantitate partiala,
-- fara atingerea legaturilor), 2 = se refactureaza (linii intregi; la validare legaturile liniei cu NIR-ul se dezactiveaza). Coloana e numai adaugata: notele
-- existente si documentele care nu sunt note de credit raman fara motiv.
ALTER TABLE purch.SupplierInvoice ADD CreditReason tinyint NULL;
GO

ALTER TABLE purch.SupplierInvoice ADD CONSTRAINT CK_SupplierInvoice_CreditReason CHECK (CreditReason IS NULL OR (CreditReason IN (1, 2) AND DocKind = 3));
GO

