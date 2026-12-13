-- Istoricul nomenclaturii combinate (PLAN-NUCLEU N1.5): fiecare cheie din core.CnCode fara nicio versiune primeste versiunea ei curenta.
-- Ruleaza dupa 43_CnCode_2026.sql (instalarea noua); la actualizari nu adauga nimic, istoricul il tine importul (usp_NomenclatureImport_Apply).
SET NOCOUNT ON;
SET XACT_ABORT ON;

INSERT INTO core.CnCodeHistory ([Key], Code, Kind, NameRo, NameEn, SupplementaryUom, ValidFrom, ValidTo, SourceVersion)
SELECT c.[Key], c.Code, c.Kind, c.NameRo, c.NameEn, c.SupplementaryUom, c.ValidFrom, c.ValidTo, c.SourceVersion
FROM core.CnCode AS c
WHERE NOT EXISTS (SELECT 1 FROM core.CnCodeHistory AS h WHERE h.[Key] = c.[Key]);
