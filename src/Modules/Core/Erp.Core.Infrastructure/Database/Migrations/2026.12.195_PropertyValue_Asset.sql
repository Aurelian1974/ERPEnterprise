-- Datele tehnice ale fisei de mijloc fix (02.15 M2, pasul M2.7e): proprietatile configurabile ale Nucleului primesc entitatea Asset
-- (core.PropertyValue cu EntityType = Asset). Id-ul fisei (fa.Asset) este bigint, deci EntityId devine bigint; indecsii pe coloana se refac.
ALTER TABLE core.PropertyDefinition DROP CONSTRAINT CK_PropertyDefinition_EntityType;
ALTER TABLE core.PropertyDefinition ADD CONSTRAINT CK_PropertyDefinition_EntityType CHECK (EntityType IN ('Partner', 'Item', 'Asset'));

DROP INDEX IX_PropertyValue_Definition ON core.PropertyValue;
DROP INDEX IX_PropertyValue_EntityId ON core.PropertyValue;
ALTER TABLE core.PropertyValue ALTER COLUMN EntityId bigint NOT NULL;
CREATE INDEX IX_PropertyValue_Definition ON core.PropertyValue (PropertyDefinitionId, EntityId) INCLUDE (ValueOptionId);
CREATE INDEX IX_PropertyValue_EntityId ON core.PropertyValue (EntityId);
