CREATE OR ALTER PROCEDURE core.usp_ItemModel_Save
    @ItemId         int,
    @Attributes     core.ItemAttributeValueInputList READONLY,
    @Allowed        core.SlotValueList READONLY,
    @ApplyDefaults  bit = 0,
    @UserId         int
AS
BEGIN
    -- Modelul articolului (02.01, 3.3.1): valorile atributelor de identitate ale familiei si valorile permise pe slot. Atributele: numai ale familiei, valoarea potrivita tipului
    -- (50021), cele obligatorii completate (50086). Valorile permise: din lista axei slotului; cele folosite de variante raman (50084). Cu @ApplyDefaults, un slot fara valori primeste
    -- paleta grupei de articole (sau a familiei). Dupa prima utilizare, valorile atributelor nu se mai schimba (50085); valorile permise se pot doar adauga.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @FamilyId int, @Used datetime2(3);
    SELECT @FamilyId = ItemFamilyId, @Used = FirstUsedAt FROM core.Item WITH (UPDLOCK, HOLDLOCK) WHERE Id = @ItemId;
    IF @@ROWCOUNT = 0
        THROW 50027, N'Articolul nu există.', 1;
    IF @FamilyId IS NULL AND (EXISTS (SELECT 1 FROM @Attributes) OR EXISTS (SELECT 1 FROM @Allowed))
        THROW 50021, N'Articolul nu are familie; alegeți întâi familia.', 1;

    IF EXISTS (SELECT 1 FROM @Attributes AS x WHERE NOT EXISTS (SELECT 1 FROM core.ItemFamilyAttribute AS fa WHERE fa.ItemFamilyId = @FamilyId AND fa.AttributeId = x.AttributeId))
        THROW 50021, N'Un atribut nu aparține familiei articolului.', 1;
    IF EXISTS (SELECT 1 FROM @Attributes AS x JOIN core.ItemAttributeDefinition AS d ON d.Id = x.AttributeId
               WHERE (d.DataType = 1 AND (x.NumberValue IS NULL OR x.TextValue IS NOT NULL OR x.ValueId IS NOT NULL))
                  OR (d.DataType = 2 AND (x.TextValue IS NULL OR x.NumberValue IS NOT NULL OR x.ValueId IS NOT NULL))
                  OR (d.DataType = 3 AND (x.ValueId IS NULL OR x.NumberValue IS NOT NULL OR x.TextValue IS NOT NULL OR NOT EXISTS (
                         SELECT 1 FROM core.ValueListValue AS v WHERE v.Id = x.ValueId AND v.ValueListId = d.ValueListId AND v.IsActive = 1)))
                  OR (x.MeasureSystemValueId IS NOT NULL AND (d.DataType <> 1 OR NOT EXISTS (
                         SELECT 1 FROM core.ValueListValue AS v WHERE v.Id = x.MeasureSystemValueId AND v.ValueListId = d.MeasureSystemListId))))
        THROW 50021, N'O valoare de atribut nu se potrivește tipului, listei sau sistemului de măsură.', 1;
    IF EXISTS (SELECT 1 FROM core.ItemFamilyAttribute AS fa WHERE fa.ItemFamilyId = @FamilyId AND fa.IsRequired = 1
               AND NOT EXISTS (SELECT 1 FROM @Attributes AS x WHERE x.AttributeId = fa.AttributeId))
        THROW 50086, N'Atributele obligatorii ale familiei trebuie completate.', 1;

    IF @Used IS NOT NULL AND (
        EXISTS (SELECT 1 FROM @Attributes AS x WHERE NOT EXISTS (SELECT 1 FROM core.ItemAttribute AS a WHERE a.ItemId = @ItemId AND a.AttributeId = x.AttributeId
                    AND ISNULL(a.NumberValue, -1) = ISNULL(x.NumberValue, -1) AND ISNULL(a.TextValue, N'') = ISNULL(x.TextValue, N'')
                    AND ISNULL(a.ValueId, 0) = ISNULL(x.ValueId, 0) AND ISNULL(a.MeasureSystemValueId, 0) = ISNULL(x.MeasureSystemValueId, 0)))
        OR EXISTS (SELECT 1 FROM core.ItemAttribute AS a WHERE a.ItemId = @ItemId AND NOT EXISTS (SELECT 1 FROM @Attributes AS x WHERE x.AttributeId = a.AttributeId)))
        THROW 50085, N'Articolul a fost folosit în documente; atributele de identitate nu se mai schimbă.', 1;

    DECLARE @Slots TABLE (Slot tinyint PRIMARY KEY, ValueListId int NOT NULL);
    INSERT INTO @Slots (Slot, ValueListId)
    SELECT s.Slot, d.ValueListId
    FROM core.ItemFamily AS f
    CROSS APPLY (VALUES (CAST(1 AS tinyint), f.Axis1AttributeId), (CAST(2 AS tinyint), f.Axis2AttributeId), (CAST(3 AS tinyint), f.Axis3AttributeId)) AS s (Slot, AttributeId)
    JOIN core.ItemAttributeDefinition AS d ON d.Id = s.AttributeId
    WHERE f.Id = @FamilyId;

    DECLARE @Final TABLE (Slot tinyint NOT NULL, ValueId int NOT NULL, PRIMARY KEY (Slot, ValueId));
    INSERT INTO @Final (Slot, ValueId) SELECT Slot, ValueId FROM @Allowed;

    IF @ApplyDefaults = 1
    BEGIN
        INSERT INTO @Final (Slot, ValueId)
        SELECT p.Slot, p.ValueId
        FROM (
            SELECT d.Slot, d.ValueId FROM core.ItemFamilyDefaultValue AS d WHERE d.ItemFamilyId = @FamilyId
            AND NOT EXISTS (SELECT 1 FROM core.ItemGroupDefaultValue AS gv JOIN core.ValueListValue AS v ON v.Id = gv.ValueId
                            JOIN @Slots AS s ON s.Slot = d.Slot AND s.ValueListId = v.ValueListId
                            WHERE gv.ItemGroupId IN (SELECT g.Id FROM core.ItemGroup AS g JOIN core.Item AS i ON i.Id = @ItemId AND i.ItemGroupId = g.Id))
            UNION
            SELECT s.Slot, gv.ValueId
            FROM @Slots AS s JOIN core.ValueListValue AS v ON v.ValueListId = s.ValueListId
            JOIN core.ItemGroupDefaultValue AS gv ON gv.ValueId = v.Id
            JOIN core.Item AS i ON i.Id = @ItemId AND i.ItemGroupId = gv.ItemGroupId
        ) AS p
        WHERE NOT EXISTS (SELECT 1 FROM @Final AS f WHERE f.Slot = p.Slot) AND NOT EXISTS (SELECT 1 FROM core.ItemAllowedValue AS e WHERE e.ItemId = @ItemId AND e.Slot = p.Slot);
    END;

    IF EXISTS (SELECT 1 FROM @Final AS f WHERE NOT EXISTS (SELECT 1 FROM @Slots AS s JOIN core.ValueListValue AS v ON v.ValueListId = s.ValueListId AND v.Id = f.ValueId WHERE s.Slot = f.Slot))
        THROW 50021, N'O valoare permisă nu aparține listei axei din slotul ei.', 1;

    -- Valorile folosite de variante raman permise (si, dupa prima utilizare, nu se scot).
    IF EXISTS (SELECT 1 FROM core.ItemVariant AS v CROSS APPLY (VALUES (CAST(1 AS tinyint), v.Axis1ValueId), (CAST(2 AS tinyint), v.Axis2ValueId), (CAST(3 AS tinyint), v.Axis3ValueId)) AS x (Slot, ValueId)
               WHERE v.ItemId = @ItemId AND x.ValueId IS NOT NULL AND (v.FirstUsedAt IS NOT NULL OR EXISTS (SELECT 1 FROM core.ItemBarcode AS b WHERE b.VariantId = v.Id))
                 AND NOT EXISTS (SELECT 1 FROM @Final AS f WHERE f.Slot = x.Slot AND f.ValueId = x.ValueId)
                 AND (EXISTS (SELECT 1 FROM @Final AS g WHERE g.Slot = x.Slot) OR @FamilyId IS NOT NULL))
        THROW 50084, N'O valoare folosită de o variantă cu coduri de bare sau documente nu se poate scoate din valorile permise.', 1;

    DELETE FROM core.ItemAttribute WHERE ItemId = @ItemId;
    INSERT INTO core.ItemAttribute (ItemId, AttributeId, NumberValue, TextValue, ValueId, MeasureSystemValueId)
    SELECT @ItemId, AttributeId, NumberValue, TextValue, ValueId, MeasureSystemValueId FROM @Attributes;

    DELETE FROM core.ItemAllowedValue WHERE ItemId = @ItemId;
    INSERT INTO core.ItemAllowedValue (ItemId, Slot, ValueId) SELECT @ItemId, Slot, ValueId FROM @Final;

    UPDATE core.Item SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @ItemId;
    SELECT Id, RowVersion FROM core.Item WHERE Id = @ItemId;
END;
