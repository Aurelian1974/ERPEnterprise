CREATE OR ALTER PROCEDURE core.usp_ItemModel_Get
    @ItemId int
AS
BEGIN
    -- Modelul articolului (02.01, 3.3.1): sloturile (axele familiei), atributele familiei cu valorile articolului, valorile permise si paleta implicita (grupa de articole, apoi familia).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id AS ItemId, i.ItemFamilyId, i.FirstUsedAt, f.VariantCreationMode, f.CollapseSingleGroup, f.LockedAt
    FROM core.Item AS i LEFT JOIN core.ItemFamily AS f ON f.Id = i.ItemFamilyId WHERE i.Id = @ItemId;
    IF @@ROWCOUNT = 0
        THROW 50027, N'Articolul nu există.', 1;

    SELECT s.Slot, d.Id AS AttributeId, d.Name AS AttributeName, d.ValueListId
    FROM core.Item AS i
    JOIN core.ItemFamily AS f ON f.Id = i.ItemFamilyId
    CROSS APPLY (VALUES (CAST(1 AS tinyint), f.Axis1AttributeId), (CAST(2 AS tinyint), f.Axis2AttributeId), (CAST(3 AS tinyint), f.Axis3AttributeId)) AS s (Slot, AttributeId)
    JOIN core.ItemAttributeDefinition AS d ON d.Id = s.AttributeId
    WHERE i.Id = @ItemId ORDER BY s.Slot;

    SELECT d.Id AS AttributeId, d.Code, d.Name, d.DataType, d.ValueListId, d.MeasureSystemListId, d.UomId, fa.IsRequired, fa.TemplateCode, fa.SortOrder,
           a.NumberValue, a.TextValue, a.ValueId, a.MeasureSystemValueId
    FROM core.Item AS i
    JOIN core.ItemFamilyAttribute AS fa ON fa.ItemFamilyId = i.ItemFamilyId
    JOIN core.ItemAttributeDefinition AS d ON d.Id = fa.AttributeId
    LEFT JOIN core.ItemAttribute AS a ON a.ItemId = i.Id AND a.AttributeId = d.Id
    WHERE i.Id = @ItemId ORDER BY fa.SortOrder, fa.Id;

    SELECT a.Slot, a.ValueId FROM core.ItemAllowedValue AS a WHERE a.ItemId = @ItemId ORDER BY a.Slot, a.ValueId;

    -- Paleta: valorile grupei de articole sau ale celei mai apropiate grupe parinte care are paleta, in limita listei fiecarui slot; altfel valorile implicite ale familiei.
    WITH Chain AS (
        SELECT g.Id, g.ParentId, 0 AS Dist FROM core.ItemGroup AS g JOIN core.Item AS i ON i.ItemGroupId = g.Id WHERE i.Id = @ItemId
        UNION ALL
        SELECT p.Id, p.ParentId, c.Dist + 1 FROM core.ItemGroup AS p JOIN Chain AS c ON p.Id = c.ParentId
    ), Slots AS (
        SELECT s.Slot, d.ValueListId
        FROM core.Item AS i JOIN core.ItemFamily AS f ON f.Id = i.ItemFamilyId
        CROSS APPLY (VALUES (CAST(1 AS tinyint), f.Axis1AttributeId), (CAST(2 AS tinyint), f.Axis2AttributeId), (CAST(3 AS tinyint), f.Axis3AttributeId)) AS s (Slot, AttributeId)
        JOIN core.ItemAttributeDefinition AS d ON d.Id = s.AttributeId WHERE i.Id = @ItemId
    ), Palette AS (
        SELECT s.Slot, gv.ValueId, DENSE_RANK() OVER (PARTITION BY s.Slot ORDER BY c.Dist) AS Rnk
        FROM Slots AS s
        JOIN core.ValueListValue AS v ON v.ValueListId = s.ValueListId AND v.IsActive = 1
        JOIN core.ItemGroupDefaultValue AS gv ON gv.ValueId = v.Id
        JOIN Chain AS c ON c.Id = gv.ItemGroupId
    )
    SELECT p.Slot, p.ValueId FROM Palette AS p WHERE p.Rnk = 1
    UNION ALL
    SELECT d.Slot, d.ValueId
    FROM core.ItemFamilyDefaultValue AS d JOIN core.Item AS i ON i.ItemFamilyId = d.ItemFamilyId
    WHERE i.Id = @ItemId AND NOT EXISTS (SELECT 1 FROM Palette AS p WHERE p.Slot = d.Slot AND p.Rnk = 1)
    ORDER BY Slot, ValueId;
END;
