-- Achizitii A7 (02.04, A7 3.7, „Termenul mediu de plata”): data la care factura de furnizor a ajuns la rest zero, din evenimentul FacturaAchitata al Finantelor (F3 5.1).
-- NULL = neachitata sau redeschisa (desfacerea alocarii). Facturile achitate inainte de aceasta migrare raman fara data (fara recuperare din fin).
ALTER TABLE purch.SupplierInvoice ADD PaidAt date NULL;
GO
