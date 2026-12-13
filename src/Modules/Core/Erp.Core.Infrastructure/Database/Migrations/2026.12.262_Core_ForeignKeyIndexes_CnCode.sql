-- Chei si indexuri in Nucleu (PLAN-NUCLEU N1.4): indexuri pe cheile straine fara index (filtrate pe NOT NULL acolo unde coloana e
-- optionala, ca IX_Item_ItemGroupId), FK UnitOfMeasure.UneceCode -> UneceUnit (lista e-Factura; seed-ul ei ruleaza acum inaintea UM,
-- 09_UneceUnits.sql) si Item.CnCode varchar(8) cu CHECK de 8 cifre, ca pe familie; acelasi CHECK si pe varianta.
UPDATE core.Item SET CnCode = NULLIF(LTRIM(RTRIM(CnCode)), N'') WHERE CnCode IS NOT NULL AND CnCode <> LTRIM(RTRIM(CnCode)) OR CnCode = N'';
UPDATE core.ItemVariant SET CnCode = NULLIF(LTRIM(RTRIM(CnCode)), '') WHERE CnCode IS NOT NULL AND CnCode <> LTRIM(RTRIM(CnCode)) OR CnCode = '';

IF EXISTS (SELECT 1 FROM core.Item WHERE CnCode IS NOT NULL AND (LEN(CnCode) <> 8 OR CnCode LIKE N'%[^0-9]%'))
   OR EXISTS (SELECT 1 FROM core.ItemVariant WHERE CnCode IS NOT NULL AND (LEN(CnCode) <> 8 OR CnCode LIKE '%[^0-9]%'))
    THROW 50051, N'Există articole sau variante cu cod NC8 care nu are 8 cifre; corectați-le înainte de actualizare.', 1;
GO

-- Codurile folosite de UM existente raman acceptate, ca in seed-ul listei (09_UneceUnits.sql, care completeaza restul dupa migrari).
INSERT INTO core.UneceUnit (Code, Name, IsCommon)
SELECT DISTINCT u.UneceCode, NULL, 0 FROM core.UnitOfMeasure AS u
WHERE NOT EXISTS (SELECT 1 FROM core.UneceUnit AS x WHERE x.Code = u.UneceCode);
GO

ALTER TABLE core.Item ALTER COLUMN CnCode varchar(8) NULL;
ALTER TABLE core.Item ADD CONSTRAINT CK_Item_CnCode CHECK (CnCode IS NULL OR (LEN(CnCode) = 8 AND CnCode NOT LIKE '%[^0-9]%'));
ALTER TABLE core.ItemVariant ADD CONSTRAINT CK_ItemVariant_CnCode CHECK (CnCode IS NULL OR (LEN(CnCode) = 8 AND CnCode NOT LIKE '%[^0-9]%'));
ALTER TABLE core.UnitOfMeasure ADD CONSTRAINT FK_UnitOfMeasure_UneceUnit FOREIGN KEY (UneceCode) REFERENCES core.UneceUnit (Code);

CREATE INDEX IX_Partner_IntraGroupCompanyId ON core.Partner (IntraGroupCompanyId) WHERE IntraGroupCompanyId IS NOT NULL;
CREATE INDEX IX_Partner_MergedIntoId ON core.Partner (MergedIntoId) WHERE MergedIntoId IS NOT NULL;
CREATE INDEX IX_Item_MergedIntoId ON core.Item (MergedIntoId) WHERE MergedIntoId IS NOT NULL;
CREATE INDEX IX_Item_DepositItemId ON core.Item (DepositItemId) WHERE DepositItemId IS NOT NULL;
CREATE INDEX IX_Item_CpvCode ON core.Item (CpvCode) WHERE CpvCode IS NOT NULL;
CREATE INDEX IX_ItemAllowedValue_ValueId ON core.ItemAllowedValue (ValueId);
CREATE INDEX IX_ItemGroupDefaultValue_ValueId ON core.ItemGroupDefaultValue (ValueId);
CREATE INDEX IX_ValueListGroup_ParentId ON core.ValueListGroup (ParentId, ValueListId) WHERE ParentId IS NOT NULL;
GO
