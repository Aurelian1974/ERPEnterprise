-- Codul de bare identifica varianta (02.01, 3.3.1; PLAN-NUCLEU N1.2): VariantId devine obligatoriu. Codurile ramase fara varianta trec
-- pe varianta implicita a articolului (fara valori de axa) sau, daca articolul nu o mai are, pe prima lui varianta, ca in 2026.12.155.
-- Orice articol are cel putin o varianta (A24), deci nu ramane niciun cod fara varianta.
UPDATE b
SET VariantId = (SELECT TOP (1) v.Id FROM core.ItemVariant AS v WHERE v.ItemId = b.ItemId
                 ORDER BY CASE WHEN v.Axis1ValueId IS NULL AND v.Axis2ValueId IS NULL AND v.Axis3ValueId IS NULL THEN 0 ELSE 1 END, v.Id)
FROM core.ItemBarcode AS b
WHERE b.VariantId IS NULL;

IF EXISTS (SELECT 1 FROM core.ItemBarcode WHERE VariantId IS NULL)
    THROW 50021, N'Există coduri de bare ale unor articole fără nicio variantă; migrarea nu poate continua.', 1;
GO

ALTER TABLE core.ItemBarcode DROP CONSTRAINT FK_ItemBarcode_Variant;
ALTER TABLE core.ItemBarcode ALTER COLUMN VariantId int NOT NULL;
ALTER TABLE core.ItemBarcode ADD CONSTRAINT FK_ItemBarcode_Variant FOREIGN KEY (VariantId, ItemId) REFERENCES core.ItemVariant (Id, ItemId);
CREATE INDEX IX_ItemBarcode_VariantId ON core.ItemBarcode (VariantId);
GO
