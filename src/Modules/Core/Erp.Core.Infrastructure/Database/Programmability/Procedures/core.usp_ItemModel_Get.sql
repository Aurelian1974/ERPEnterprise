CREATE OR ALTER PROCEDURE core.usp_ItemModel_Get
    @ItemId int
AS
BEGIN
    -- Modelul articolului (02.01, 3.3.1): sloturile (axele familiei), atributele familiei cu valorile articolului, valorile permise si cele propuse
    -- (core.fn_ItemModel_Palette). Cifrele (SP-29): Slot 1, 2, 3 = axele familiei, in ordinea Axis1-Axis3AttributeId.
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

    SELECT p.Slot, p.ValueId FROM core.fn_ItemModel_Palette(@ItemId) AS p ORDER BY p.Slot, p.ValueId;
END;
