-- 02.04 (A6 3.1, 4.7; R211): declaratia vamala stornata isi elibereaza MRN-ul, ca declaratia sa se poata inregistra din nou, sau rectificata, cu acelasi MRN
-- (ca la factura de furnizor, A5 4.11). MRN-ul ramane unic intre declaratiile in ciorna (1) si validate (3); cele stornate (4) si anulate (9) nu mai conteaza.
-- Randurile din index sunt o parte din cele de pana acum, deci crearea lui nu poate gasi dubluri.
DROP INDEX UX_ImportCustomsDeclaration_Mrn ON purch.ImportCustomsDeclaration;
CREATE UNIQUE INDEX UX_ImportCustomsDeclaration_Mrn ON purch.ImportCustomsDeclaration (CompanyId, Mrn) WHERE [Status] IN (1, 3) AND ReversalOfId IS NULL;
GO
