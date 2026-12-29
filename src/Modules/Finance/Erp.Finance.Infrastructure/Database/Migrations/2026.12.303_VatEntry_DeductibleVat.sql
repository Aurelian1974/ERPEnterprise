-- 02.02 (C4 3.1; R209): randul facturii de furnizor aduna pe un tip de operatiune si o cota linii cu deductibilitate diferita, deci TVA-ul dedus nu mai iese
-- dintr-un singur procent. DeductibleVatRon tine TVA-ul trecut de nota contabila pe 4426 (sau pe 4428 la TVA la incasare), cu semnul randului. NULL: TVA-ul
-- dedus iese din DeductionPercent, ca pana acum (deconturile de cheltuieli si randurile de dinaintea coloanei); vanzarile nu il au.
ALTER TABLE fin.VatEntry ADD DeductibleVatRon decimal(19,2) NULL;
GO
ALTER TABLE fin.VatEntry ADD CONSTRAINT CK_VatEntry_DeductibleVat CHECK (DeductibleVatRon IS NULL OR Direction = 2);
