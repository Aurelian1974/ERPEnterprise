-- 02.02 Contabilitate, C4.1b (RAMAS 1.29): statusul e-Factura pe randul registrului de TVA (C4 3.1, pentru comparatia RO e-TVA: 1 in e-Factura,
-- 2 lipsa din e-Factura, NULL nu se aplica) si cota de deducere a TVA pe tipul de cheltuiala (deducerea limitata, de exemplu 50% la
-- autoturisme, art. 298 Cod fiscal), copiata pe randurile registrului scrise din deconturile de cheltuieli.
ALTER TABLE fin.VatEntry ADD EInvoiceStatus tinyint NULL;
GO
ALTER TABLE fin.VatEntry ADD CONSTRAINT CK_VatEntry_EInvoiceStatus CHECK (EInvoiceStatus IS NULL OR EInvoiceStatus IN (1, 2));

ALTER TABLE fin.ExpenseType ADD VatDeductionPercent decimal(5,2) NOT NULL CONSTRAINT DF_ExpenseType_VatDeductionPercent DEFAULT (100);
GO
ALTER TABLE fin.ExpenseType ADD CONSTRAINT CK_ExpenseType_VatDeductionPercent CHECK (VatDeductionPercent BETWEEN 0 AND 100);
