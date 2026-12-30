-- Reducerea de pret pe marfa facturata (02.04, A5 4.11; R212): nota de credit cu CreditReason 3, cu liniile legate de liniile facturii reduse. Constrangerea primeste
-- valoarea noua; 1 (facturat in plus) si 2 (se refactureaza) raman ca in 2026.12.302.
ALTER TABLE purch.SupplierInvoice DROP CONSTRAINT CK_SupplierInvoice_CreditReason;
ALTER TABLE purch.SupplierInvoice ADD CONSTRAINT CK_SupplierInvoice_CreditReason CHECK (CreditReason IS NULL OR (CreditReason IN (1, 2, 3) AND DocKind = 3));

-- CostAdjustmentRon = corectia de cost a marfii facute de linia notei la validare, in lei (cu minus cand costul scade). Difera de valoarea liniei cand factura avea o
-- diferenta de pret fata de NIR neacceptata: reducerea o acopera intai pe ea. NULL la celelalte linii si la nota in ciorna.
ALTER TABLE purch.SupplierInvoiceLine ADD CostAdjustmentRon decimal(19,4) NULL;
GO
