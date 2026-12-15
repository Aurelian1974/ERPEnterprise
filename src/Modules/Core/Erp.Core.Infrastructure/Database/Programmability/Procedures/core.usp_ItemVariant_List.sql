CREATE OR ALTER PROCEDURE core.usp_ItemVariant_List
    @ItemId int
AS
BEGIN
    -- Tab-ul „Variante” al articolului (02.01, 3.3.1): variantele cu valorile axelor, apoi sloturile (axele familiei) si valorile permise pe slot.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT v.Id, v.ItemId, v.Uid, v.Code, v.Name, v.IsActive, v.Axis1ValueId, v.Axis2ValueId, v.Axis3ValueId,
           CONCAT_WS(N' / ', a1.Name, a2.Name, a3.Name) AS AxisText, v.FirstUsedAt,
           (SELECT COUNT(*) FROM core.ItemBarcode AS b WHERE b.VariantId = v.Id AND b.IsActive = 1) AS BarcodeCount, v.RowVersion
    FROM core.ItemVariant AS v
    LEFT JOIN core.ValueListValue AS a1 ON a1.Id = v.Axis1ValueId
    LEFT JOIN core.ValueListValue AS a2 ON a2.Id = v.Axis2ValueId
    LEFT JOIN core.ValueListValue AS a3 ON a3.Id = v.Axis3ValueId
    WHERE v.ItemId = @ItemId
    ORDER BY v.IsActive DESC, a1.SortOrder, a2.SortOrder, a3.SortOrder, v.CodeKey;

    SELECT s.Slot, d.Id AS AttributeId, d.Name AS AttributeName, d.ValueListId, f.VariantCreationMode
    FROM core.Item AS i
    JOIN core.ItemFamily AS f ON f.Id = i.ItemFamilyId
    CROSS APPLY (VALUES (CAST(1 AS tinyint), f.Axis1AttributeId), (CAST(2 AS tinyint), f.Axis2AttributeId), (CAST(3 AS tinyint), f.Axis3AttributeId)) AS s (Slot, AttributeId)
    JOIN core.ItemAttributeDefinition AS d ON d.Id = s.AttributeId
    WHERE i.Id = @ItemId
    ORDER BY s.Slot;

    SELECT a.Slot, v.Id AS ValueId, v.Code, v.Name, v.ColorHex, v.GroupId, v.SortOrder
    FROM core.ItemAllowedValue AS a
    JOIN core.ValueListValue AS v ON v.Id = a.ValueId
    WHERE a.ItemId = @ItemId AND v.IsActive = 1
    ORDER BY a.Slot, v.SortOrder, v.Name;
END;
