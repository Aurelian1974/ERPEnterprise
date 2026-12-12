-- Clasificarea imobilelor pentru regimul TVA la vanzare (02.15 M5.3, raspunsul 13 al expertului contabil, plan 5.1): pe fisele de terenuri si cladiri
-- (grupa cu contul 211x sau 212x) se tine felul imobilului (1 constructie noua, 2 teren construibil, 3 constructie veche, 4 teren neconstruibil) si
-- daca s-a exercitat optiunea de taxare (numai pentru 3 si 4, scutite altfel dupa art. 292 alin. (2) lit. f) din Codul fiscal). FV-MF deriva din ele
-- regimul TVA propus: 1 si 2 taxabile prin efectul legii, 3 si 4 scutite sau, cu optiunea, taxabile; intre persoane inregistrate, taxare inversa
-- (art. 331 alin. (2) lit. g)).
ALTER TABLE fa.Asset ADD
    PropertyVatClass   tinyint  NULL CONSTRAINT CK_Asset_PropertyVatClass CHECK (PropertyVatClass IN (1, 2, 3, 4)),
    PropertyVatOption  bit      NOT NULL CONSTRAINT DF_Asset_PropertyVatOption DEFAULT (0);
GO

ALTER TABLE fa.Asset ADD CONSTRAINT CK_Asset_PropertyVatOption CHECK (PropertyVatOption = 0 OR PropertyVatClass IN (3, 4));
GO
