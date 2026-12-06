-- Modelul articolelor cu variante configurabile (02.01, 3.3.1; A3): liste de valori cu grupe, atribute de identitate, familii cu axe, niveluri de stoc si
-- valori implicite, valori permise pe model si variante pe sloturi de axa. Inlocuieste atributele de varianta din 2026.11.026 (ItemAttribute, ItemAttributeValue,
-- ItemVariantValue, ValueKey): datele existente se convertesc in liste de valori, atribute de identitate si familii (cate una pentru fiecare combinatie de axe).

-- 1. Listele de valori (3.3.1): domeniul unei axe sau al unui atribut de tip lista, comun grupului; grupele sunt ierarhice (cel mult 3 niveluri) si apartin listei.
CREATE TABLE core.ValueList (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ValueList PRIMARY KEY,
    Code              nvarchar(30)      NOT NULL,
    CodeKey           AS UPPER(Code) PERSISTED,
    Name              nvarchar(120)     NOT NULL,
    ProducerPartnerId int               NULL CONSTRAINT FK_ValueList_Producer REFERENCES core.Partner (Id),
    IsActive          bit               NOT NULL CONSTRAINT DF_ValueList_IsActive DEFAULT (1),
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_ValueList_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    ModifiedAt        datetime2(3)      NULL,
    ModifiedBy        int               NULL,
    RowVersion        rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_ValueList_CodeKey ON core.ValueList (CodeKey);
GO

CREATE TABLE core.ValueListGroup (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ValueListGroup PRIMARY KEY,
    ValueListId int               NOT NULL CONSTRAINT FK_ValueListGroup_List REFERENCES core.ValueList (Id),
    ParentId    int               NULL,
    Code        nvarchar(30)      NOT NULL,
    CodeKey     AS UPPER(Code) PERSISTED,
    Name        nvarchar(120)     NOT NULL,
    Depth       tinyint           NOT NULL,
    SortOrder   int               NOT NULL CONSTRAINT DF_ValueListGroup_SortOrder DEFAULT (100),
    IsActive    bit               NOT NULL CONSTRAINT DF_ValueListGroup_IsActive DEFAULT (1),
    CreatedAt   datetime2(3)      NOT NULL CONSTRAINT DF_ValueListGroup_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy   int               NOT NULL,
    ModifiedAt  datetime2(3)      NULL,
    ModifiedBy  int               NULL,
    RowVersion  rowversion        NOT NULL,
    CONSTRAINT UQ_ValueListGroup_List UNIQUE (Id, ValueListId),
    CONSTRAINT FK_ValueListGroup_Parent FOREIGN KEY (ParentId, ValueListId) REFERENCES core.ValueListGroup (Id, ValueListId),
    CONSTRAINT CK_ValueListGroup_Depth CHECK (Depth BETWEEN 1 AND 3 AND (ParentId IS NOT NULL OR Depth = 1))
);
CREATE UNIQUE INDEX UX_ValueListGroup_Code ON core.ValueListGroup (ValueListId, CodeKey);
GO

-- Inchiderea tranzitiva a arborelui de grupe, refacuta la salvare (servește la pret si la arborele de stoc fara CTE recursiv); Distance 0 = grupa insasi.
CREATE TABLE core.ValueListGroupAncestor (
    GroupId         int     NOT NULL CONSTRAINT FK_ValueListGroupAncestor_Group REFERENCES core.ValueListGroup (Id),
    AncestorGroupId int     NOT NULL CONSTRAINT FK_ValueListGroupAncestor_Ancestor REFERENCES core.ValueListGroup (Id),
    Distance        tinyint NOT NULL,
    CONSTRAINT PK_ValueListGroupAncestor PRIMARY KEY (GroupId, AncestorGroupId)
);
CREATE INDEX IX_ValueListGroupAncestor_Ancestor ON core.ValueListGroupAncestor (AncestorGroupId, GroupId);
GO

CREATE TABLE core.ValueListValue (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ValueListValue PRIMARY KEY,
    ValueListId int               NOT NULL CONSTRAINT FK_ValueListValue_List REFERENCES core.ValueList (Id),
    GroupId     int               NULL,
    Code        nvarchar(30)      NOT NULL,
    CodeKey     AS UPPER(Code) PERSISTED,
    Name        nvarchar(120)     NOT NULL,
    ColorHex    char(7)           NULL,
    SortOrder   int               NOT NULL CONSTRAINT DF_ValueListValue_SortOrder DEFAULT (100),
    IsActive    bit               NOT NULL CONSTRAINT DF_ValueListValue_IsActive DEFAULT (1),
    CreatedAt   datetime2(3)      NOT NULL CONSTRAINT DF_ValueListValue_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy   int               NOT NULL,
    ModifiedAt  datetime2(3)      NULL,
    ModifiedBy  int               NULL,
    RowVersion  rowversion        NOT NULL,
    CONSTRAINT UQ_ValueListValue_List UNIQUE (Id, ValueListId),
    CONSTRAINT FK_ValueListValue_Group FOREIGN KEY (GroupId, ValueListId) REFERENCES core.ValueListGroup (Id, ValueListId),
    CONSTRAINT CK_ValueListValue_Color CHECK (ColorHex IS NULL OR ColorHex LIKE '#[0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]')
);
CREATE UNIQUE INDEX UX_ValueListValue_Code ON core.ValueListValue (ValueListId, CodeKey);
CREATE INDEX IX_ValueListValue_Group ON core.ValueListValue (GroupId) WHERE GroupId IS NOT NULL;
GO

-- 2. Definitiile atributelor de identitate si de axa. DataType: 1 numar, 2 text, 3 lista. O axa e un atribut de tip lista.
CREATE TABLE core.ItemAttributeDefinition (
    Id                  int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemAttributeDefinition PRIMARY KEY,
    Code                nvarchar(30)      NOT NULL,
    CodeKey             AS UPPER(Code) PERSISTED,
    Name                nvarchar(120)     NOT NULL,
    DataType            tinyint           NOT NULL,
    ValueListId         int               NULL CONSTRAINT FK_ItemAttributeDefinition_List REFERENCES core.ValueList (Id),
    MeasureSystemListId int               NULL CONSTRAINT FK_ItemAttributeDefinition_Systems REFERENCES core.ValueList (Id),
    UomId               int               NULL CONSTRAINT FK_ItemAttributeDefinition_Uom REFERENCES core.UnitOfMeasure (Id),
    SortOrder           int               NOT NULL CONSTRAINT DF_ItemAttributeDefinition_SortOrder DEFAULT (100),
    IsActive            bit               NOT NULL CONSTRAINT DF_ItemAttributeDefinition_IsActive DEFAULT (1),
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_ItemAttributeDefinition_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int               NOT NULL,
    ModifiedAt          datetime2(3)      NULL,
    ModifiedBy          int               NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT CK_ItemAttributeDefinition_Type CHECK (DataType IN (1, 2, 3)),
    CONSTRAINT CK_ItemAttributeDefinition_List CHECK ((DataType = 3 AND ValueListId IS NOT NULL) OR (DataType <> 3 AND ValueListId IS NULL)),
    CONSTRAINT CK_ItemAttributeDefinition_Systems CHECK (MeasureSystemListId IS NULL OR DataType = 1)
);
CREATE UNIQUE INDEX UX_ItemAttributeDefinition_CodeKey ON core.ItemAttributeDefinition (CodeKey);
GO

-- 3. Conversia datelor existente (atribute de varianta -> liste de valori + atribute de tip lista).
-- Tabele de punte pe durata migrarii (se sterg la sfarsit); #temp nu ramane sigur intre loturi.
CREATE TABLE core.MigAttrMap (OldId int NOT NULL PRIMARY KEY, NewId int NOT NULL, ListId int NOT NULL);
CREATE TABLE core.MigValueMap (OldId int NOT NULL PRIMARY KEY, NewId int NOT NULL, NewAttrId int NOT NULL);

DECLARE @OldAttr int, @Code nvarchar(20), @Name nvarchar(100), @Sort int, @Active bit, @ListId int, @DefId int;
DECLARE attrs CURSOR LOCAL FAST_FORWARD FOR SELECT Id, Code, Name, SortOrder, IsActive FROM core.ItemAttribute ORDER BY Id;
OPEN attrs;
FETCH NEXT FROM attrs INTO @OldAttr, @Code, @Name, @Sort, @Active;
WHILE @@FETCH_STATUS = 0
BEGIN
    INSERT INTO core.ValueList (Code, Name, IsActive, CreatedBy) VALUES (@Code, @Name, @Active, 1);
    SET @ListId = SCOPE_IDENTITY();
    INSERT INTO core.ItemAttributeDefinition (Code, Name, DataType, ValueListId, SortOrder, IsActive, CreatedBy) VALUES (@Code, @Name, 3, @ListId, @Sort, @Active, 1);
    SET @DefId = SCOPE_IDENTITY();
    INSERT INTO core.MigAttrMap (OldId, NewId, ListId) VALUES (@OldAttr, @DefId, @ListId);

    INSERT INTO core.ValueListValue (ValueListId, Code, Name, SortOrder, IsActive, CreatedBy)
    SELECT @ListId, v.Code, v.Name, v.SortOrder, v.IsActive, 1 FROM core.ItemAttributeValue AS v WHERE v.AttributeId = @OldAttr;
    INSERT INTO core.MigValueMap (OldId, NewId, NewAttrId)
    SELECT v.Id, n.Id, @DefId FROM core.ItemAttributeValue AS v JOIN core.ValueListValue AS n ON n.ValueListId = @ListId AND n.CodeKey = v.CodeKey WHERE v.AttributeId = @OldAttr;
    FETCH NEXT FROM attrs INTO @OldAttr, @Code, @Name, @Sort, @Active;
END;
CLOSE attrs;
DEALLOCATE attrs;
GO

-- 4. Familia: axe, mod de creare a variantelor, sabloane si blocare; apoi tabelele ei (3.3.1).
ALTER TABLE core.ItemFamily ADD
    Axis1AttributeId    int           NULL CONSTRAINT FK_ItemFamily_Axis1 REFERENCES core.ItemAttributeDefinition (Id),
    Axis2AttributeId    int           NULL CONSTRAINT FK_ItemFamily_Axis2 REFERENCES core.ItemAttributeDefinition (Id),
    Axis3AttributeId    int           NULL CONSTRAINT FK_ItemFamily_Axis3 REFERENCES core.ItemAttributeDefinition (Id),
    VariantCreationMode tinyint       NOT NULL CONSTRAINT DF_ItemFamily_VariantCreationMode DEFAULT (1),
    CollapseSingleGroup bit           NOT NULL CONSTRAINT DF_ItemFamily_CollapseSingleGroup DEFAULT (0),
    NameTemplate        nvarchar(250) NULL,
    SkuTemplate         nvarchar(100) NULL,
    LockedAt            datetime2(3)  NULL;
GO
ALTER TABLE core.ItemFamily ADD CONSTRAINT CK_ItemFamily_Slots CHECK (
    (Axis2AttributeId IS NULL OR Axis1AttributeId IS NOT NULL) AND (Axis3AttributeId IS NULL OR Axis2AttributeId IS NOT NULL)
    AND (Axis2AttributeId IS NULL OR Axis2AttributeId <> Axis1AttributeId)
    AND (Axis3AttributeId IS NULL OR (Axis3AttributeId <> Axis1AttributeId AND Axis3AttributeId <> Axis2AttributeId)));
ALTER TABLE core.ItemFamily ADD CONSTRAINT CK_ItemFamily_Mode CHECK (VariantCreationMode IN (1, 2));
GO

CREATE TABLE core.ItemFamilyAttribute (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemFamilyAttribute PRIMARY KEY,
    ItemFamilyId int           NOT NULL CONSTRAINT FK_ItemFamilyAttribute_Family REFERENCES core.ItemFamily (Id),
    AttributeId  int           NOT NULL CONSTRAINT FK_ItemFamilyAttribute_Attribute REFERENCES core.ItemAttributeDefinition (Id),
    SortOrder    int           NOT NULL CONSTRAINT DF_ItemFamilyAttribute_SortOrder DEFAULT (100),
    IsRequired   bit           NOT NULL CONSTRAINT DF_ItemFamilyAttribute_IsRequired DEFAULT (0),
    TemplateCode nvarchar(30)  NOT NULL,
    CONSTRAINT UQ_ItemFamilyAttribute_Attribute UNIQUE (ItemFamilyId, AttributeId),
    CONSTRAINT UQ_ItemFamilyAttribute_Template UNIQUE (ItemFamilyId, TemplateCode)
);
GO

CREATE TABLE core.ItemFamilyStockLevel (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemFamilyStockLevel PRIMARY KEY,
    ItemFamilyId int     NOT NULL CONSTRAINT FK_ItemFamilyStockLevel_Family REFERENCES core.ItemFamily (Id),
    [Level]      tinyint NOT NULL,
    Slot         tinyint NOT NULL,
    Source       tinyint NOT NULL,
    GroupDepth   tinyint NULL,
    CONSTRAINT UQ_ItemFamilyStockLevel_Level UNIQUE (ItemFamilyId, [Level]),
    CONSTRAINT CK_ItemFamilyStockLevel_Level CHECK ([Level] BETWEEN 1 AND 3 AND Slot BETWEEN 1 AND 3),
    CONSTRAINT CK_ItemFamilyStockLevel_Source CHECK ((Source = 1 AND GroupDepth BETWEEN 1 AND 3) OR (Source = 2 AND GroupDepth IS NULL))
);
GO

CREATE TABLE core.ItemFamilyDefaultValue (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemFamilyDefaultValue PRIMARY KEY,
    ItemFamilyId int     NOT NULL CONSTRAINT FK_ItemFamilyDefaultValue_Family REFERENCES core.ItemFamily (Id),
    Slot         tinyint NOT NULL,
    ValueId      int     NOT NULL CONSTRAINT FK_ItemFamilyDefaultValue_Value REFERENCES core.ValueListValue (Id),
    CONSTRAINT UQ_ItemFamilyDefaultValue UNIQUE (ItemFamilyId, Slot, ValueId),
    CONSTRAINT CK_ItemFamilyDefaultValue_Slot CHECK (Slot BETWEEN 1 AND 3)
);
GO

-- Paleta grupei de articole: valorile implicite ale modelelor din grupa, pentru slotul a carui axa foloseste lista valorii; se mosteneste de la grupa parinte.
CREATE TABLE core.ItemGroupDefaultValue (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemGroupDefaultValue PRIMARY KEY,
    ItemGroupId int NOT NULL CONSTRAINT FK_ItemGroupDefaultValue_Group REFERENCES core.ItemGroup (Id),
    ValueId     int NOT NULL CONSTRAINT FK_ItemGroupDefaultValue_Value REFERENCES core.ValueListValue (Id),
    CONSTRAINT UQ_ItemGroupDefaultValue UNIQUE (ItemGroupId, ValueId)
);
GO

-- 5. Articolul (modelul): prima utilizare, valorile atributelor de identitate si valorile permise pe sloturi.
ALTER TABLE core.Item ADD FirstUsedAt datetime2(3) NULL;
GO

CREATE TABLE core.ItemAttribute_New (
    Id                    int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemAttribute_New PRIMARY KEY,
    ItemId                int           NOT NULL CONSTRAINT FK_ItemAttribute_Item REFERENCES core.Item (Id),
    AttributeId           int           NOT NULL CONSTRAINT FK_ItemAttribute_Definition REFERENCES core.ItemAttributeDefinition (Id),
    NumberValue           decimal(19,6) NULL,
    TextValue             nvarchar(250) NULL,
    ValueId               int           NULL CONSTRAINT FK_ItemAttribute_Value REFERENCES core.ValueListValue (Id),
    MeasureSystemValueId  int           NULL CONSTRAINT FK_ItemAttribute_System REFERENCES core.ValueListValue (Id),
    CONSTRAINT UQ_ItemAttribute_Item UNIQUE (ItemId, AttributeId),
    CONSTRAINT CK_ItemAttribute_OneValue CHECK ((CASE WHEN NumberValue IS NULL THEN 0 ELSE 1 END) + (CASE WHEN TextValue IS NULL THEN 0 ELSE 1 END)
                                                + (CASE WHEN ValueId IS NULL THEN 0 ELSE 1 END) = 1)
);
CREATE INDEX IX_ItemAttribute_Number ON core.ItemAttribute_New (AttributeId, NumberValue) WHERE NumberValue IS NOT NULL;
CREATE INDEX IX_ItemAttribute_Value ON core.ItemAttribute_New (AttributeId, ValueId) WHERE ValueId IS NOT NULL;
GO

CREATE TABLE core.ItemAllowedValue (
    Id      int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemAllowedValue PRIMARY KEY,
    ItemId  int     NOT NULL CONSTRAINT FK_ItemAllowedValue_Item REFERENCES core.Item (Id),
    Slot    tinyint NOT NULL,
    ValueId int     NOT NULL CONSTRAINT FK_ItemAllowedValue_Value REFERENCES core.ValueListValue (Id),
    CONSTRAINT UQ_ItemAllowedValue UNIQUE (ItemId, Slot, ValueId),
    CONSTRAINT CK_ItemAllowedValue_Slot CHECK (Slot BETWEEN 1 AND 3)
);
GO

-- 6. Varianta: valorile axelor pe sloturi (combinatie unica pe articol), Uid stabil, prima utilizare. SKU-ul devine unic in instalare.
ALTER TABLE core.ItemVariant ADD
    Axis1ValueId int              NULL CONSTRAINT FK_ItemVariant_Axis1 REFERENCES core.ValueListValue (Id),
    Axis2ValueId int              NULL CONSTRAINT FK_ItemVariant_Axis2 REFERENCES core.ValueListValue (Id),
    Axis3ValueId int              NULL CONSTRAINT FK_ItemVariant_Axis3 REFERENCES core.ValueListValue (Id),
    Uid          uniqueidentifier NOT NULL CONSTRAINT DF_ItemVariant_Uid DEFAULT (NEWID()),
    FirstUsedAt  datetime2(3)     NULL;
GO

-- Familie pentru fiecare combinatie de atribute folosite pana acum: axele in ordinea atributelor (cel mult 3), valorile folosite devin valori permise.
DECLARE @Used TABLE (ItemId int NOT NULL, NewAttrId int NOT NULL, SortOrder int NOT NULL, Slot int NOT NULL, PRIMARY KEY (ItemId, NewAttrId));
INSERT INTO @Used (ItemId, NewAttrId, SortOrder, Slot)
SELECT x.ItemId, x.NewAttrId, x.SortOrder, ROW_NUMBER() OVER (PARTITION BY x.ItemId ORDER BY x.SortOrder, x.NewAttrId)
FROM (SELECT DISTINCT v.ItemId, m.NewAttrId, d.SortOrder
      FROM core.ItemVariantValue AS x
      JOIN core.ItemVariant AS v ON v.Id = x.VariantId
      JOIN core.MigValueMap AS m ON m.OldId = x.ValueId
      JOIN core.ItemAttributeDefinition AS d ON d.Id = m.NewAttrId) AS x;
IF EXISTS (SELECT 1 FROM @Used WHERE Slot > 3)
    THROW 50021, N'Conversia variantelor: un articol folosește mai mult de 3 atribute de variantă; modelul nou permite cel mult 3 axe.', 1;

DECLARE @Sig TABLE (ItemId int NOT NULL PRIMARY KEY, A1 int NULL, A2 int NULL, A3 int NULL);
INSERT INTO @Sig (ItemId, A1, A2, A3)
SELECT ItemId, MAX(CASE WHEN Slot = 1 THEN NewAttrId END), MAX(CASE WHEN Slot = 2 THEN NewAttrId END), MAX(CASE WHEN Slot = 3 THEN NewAttrId END)
FROM @Used GROUP BY ItemId;

DECLARE @Families TABLE (A1 int NULL, A2 int NULL, A3 int NULL, FamilyId int NULL);
INSERT INTO @Families (A1, A2, A3) SELECT DISTINCT A1, A2, A3 FROM @Sig;
DECLARE @N int = 0, @A1 int, @A2 int, @A3 int, @FamilyId int, @FamName nvarchar(120);
DECLARE fam CURSOR LOCAL FAST_FORWARD FOR SELECT A1, A2, A3 FROM @Families;
OPEN fam;
FETCH NEXT FROM fam INTO @A1, @A2, @A3;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @N += 1;
    SET @FamName = LEFT(CONCAT_WS(N' / ', (SELECT Name FROM core.ItemAttributeDefinition WHERE Id = @A1), (SELECT Name FROM core.ItemAttributeDefinition WHERE Id = @A2),
                                  (SELECT Name FROM core.ItemAttributeDefinition WHERE Id = @A3)), 120);
    INSERT INTO core.ItemFamily (Code, Name, IsActive, CreatedBy, Axis1AttributeId, Axis2AttributeId, Axis3AttributeId)
    VALUES (N'MIGRAT' + CAST(@N AS nvarchar(10)), @FamName, 1, 1, @A1, @A2, @A3);
    SET @FamilyId = SCOPE_IDENTITY();
    UPDATE @Families SET FamilyId = @FamilyId WHERE ISNULL(A1, 0) = ISNULL(@A1, 0) AND ISNULL(A2, 0) = ISNULL(@A2, 0) AND ISNULL(A3, 0) = ISNULL(@A3, 0);
    FETCH NEXT FROM fam INTO @A1, @A2, @A3;
END;
CLOSE fam;
DEALLOCATE fam;

UPDATE i SET ItemFamilyId = f.FamilyId
FROM core.Item AS i
JOIN @Sig AS s ON s.ItemId = i.Id
JOIN @Families AS f ON ISNULL(f.A1, 0) = ISNULL(s.A1, 0) AND ISNULL(f.A2, 0) = ISNULL(s.A2, 0) AND ISNULL(f.A3, 0) = ISNULL(s.A3, 0);

UPDATE v
SET Axis1ValueId = (SELECT m.NewId FROM core.ItemVariantValue AS x JOIN core.MigValueMap AS m ON m.OldId = x.ValueId JOIN @Used AS u ON u.ItemId = v.ItemId AND u.NewAttrId = m.NewAttrId
                    WHERE x.VariantId = v.Id AND u.Slot = 1),
    Axis2ValueId = (SELECT m.NewId FROM core.ItemVariantValue AS x JOIN core.MigValueMap AS m ON m.OldId = x.ValueId JOIN @Used AS u ON u.ItemId = v.ItemId AND u.NewAttrId = m.NewAttrId
                    WHERE x.VariantId = v.Id AND u.Slot = 2),
    Axis3ValueId = (SELECT m.NewId FROM core.ItemVariantValue AS x JOIN core.MigValueMap AS m ON m.OldId = x.ValueId JOIN @Used AS u ON u.ItemId = v.ItemId AND u.NewAttrId = m.NewAttrId
                    WHERE x.VariantId = v.Id AND u.Slot = 3)
FROM core.ItemVariant AS v
WHERE v.ValueKey <> '';

INSERT INTO core.ItemAllowedValue (ItemId, Slot, ValueId)
SELECT DISTINCT v.ItemId, s.Slot, s.ValueId
FROM core.ItemVariant AS v
CROSS APPLY (VALUES (1, v.Axis1ValueId), (2, v.Axis2ValueId), (3, v.Axis3ValueId)) AS s (Slot, ValueId)
WHERE s.ValueId IS NOT NULL;

-- Codurile de bare fara varianta trec pe varianta implicita (sau pe prima varianta) a articolului: un cod de bare identifica varianta (3.3.1).
UPDATE b SET VariantId = (SELECT TOP (1) v.Id FROM core.ItemVariant AS v WHERE v.ItemId = b.ItemId ORDER BY CASE WHEN v.ValueKey = '' THEN 0 ELSE 1 END, v.Id)
FROM core.ItemBarcode AS b WHERE b.VariantId IS NULL;

-- SKU unic in instalare: variantele din atribute (cod = sufix unic pe articol) primesc codul articolului ca prefix.
UPDATE v SET Code = LEFT(i.Code + N'-' + v.Code, 50)
FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId
WHERE v.ValueKey <> '';
UPDATE v SET Code = LEFT(v.Code, 40) + N'-' + CAST(v.Id AS nvarchar(9))
FROM core.ItemVariant AS v
WHERE EXISTS (SELECT 1 FROM core.ItemVariant AS o WHERE o.CodeKey = v.CodeKey AND o.Id < v.Id);
GO

-- 7. Se elimina modelul vechi si se pune cel nou in locul lui.
DROP PROCEDURE IF EXISTS core.usp_ItemAttribute_List;
DROP PROCEDURE IF EXISTS core.usp_ItemAttribute_Save;
DROP INDEX UX_ItemVariant_ValueKey ON core.ItemVariant;
DROP INDEX UX_ItemVariant_Code ON core.ItemVariant;
ALTER TABLE core.ItemVariant DROP CONSTRAINT DF_ItemVariant_ValueKey;
ALTER TABLE core.ItemVariant DROP COLUMN ValueKey;
DROP TABLE core.ItemVariantValue;
DROP TABLE core.ItemAttributeValue;
DROP TABLE core.ItemAttribute;
DROP TYPE core.ItemAttributeValueList;
DROP TABLE core.MigValueMap;
DROP TABLE core.MigAttrMap;
EXEC sp_rename N'core.ItemAttribute_New', N'ItemAttribute';
EXEC sp_rename N'core.PK_ItemAttribute_New', N'PK_ItemAttribute', N'OBJECT';
GO

CREATE UNIQUE INDEX UX_ItemVariant_Code ON core.ItemVariant (CodeKey);
CREATE UNIQUE INDEX UX_ItemVariant_Uid ON core.ItemVariant (Uid);
-- Combinatia de axe e unica pe articol; variantele fara axe (varianta implicita) nu intra aici, o singura varianta implicita o garanteaza procedurile.
CREATE UNIQUE INDEX UQ_ItemVariant_Axes ON core.ItemVariant (ItemId, Axis1ValueId, Axis2ValueId, Axis3ValueId) WHERE Axis1ValueId IS NOT NULL;
GO

-- Tipurile pentru listele din proceduri (SQL-?: core.<Nume>List).
CREATE TYPE core.FamilyAttributeList AS TABLE (AttributeId int NOT NULL PRIMARY KEY, SortOrder int NOT NULL, IsRequired bit NOT NULL, TemplateCode nvarchar(30) NOT NULL);
CREATE TYPE core.FamilyStockLevelList AS TABLE ([Level] tinyint NOT NULL PRIMARY KEY, Slot tinyint NOT NULL, Source tinyint NOT NULL, GroupDepth tinyint NULL);
CREATE TYPE core.SlotValueList AS TABLE (Slot tinyint NOT NULL, ValueId int NOT NULL, PRIMARY KEY (Slot, ValueId));
CREATE TYPE core.ItemAttributeValueInputList AS TABLE (AttributeId int NOT NULL PRIMARY KEY, NumberValue decimal(19,6) NULL, TextValue nvarchar(250) NULL, ValueId int NULL, MeasureSystemValueId int NULL);
GO
