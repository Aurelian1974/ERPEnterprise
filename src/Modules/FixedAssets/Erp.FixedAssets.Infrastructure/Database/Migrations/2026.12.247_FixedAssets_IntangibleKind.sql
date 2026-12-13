-- Felul necorporalei pe grupa (plan 5.1, 13.12.2026; Codul fiscal art. 28 alin. (9), forma consolidata verificata): 0 alte necorporale (amortizare
-- fiscala liniara), 1 brevet de inventie (si degresiva sau accelerata), 2 program informatic (liniara sau degresiva, pe 3 ani). Numai pe grupele
-- necorporale (Nature 2). Grupele existente raman 0: aceeasi regula ca pana acum (numai liniar pe regimul fiscal).
ALTER TABLE fa.AssetGroup ADD IntangibleKind tinyint NOT NULL
    CONSTRAINT DF_AssetGroup_IntangibleKind DEFAULT (0)
    CONSTRAINT CK_AssetGroup_IntangibleKind CHECK (IntangibleKind IN (0, 1, 2));
GO

ALTER TABLE fa.AssetGroup ADD CONSTRAINT CK_AssetGroup_IntangibleKindNature CHECK (IntangibleKind = 0 OR Nature = 2);
GO
