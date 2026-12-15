CREATE OR ALTER PROCEDURE core.usp_ItemAttributeDefinition_List
AS
BEGIN
    -- Definitiile atributelor de identitate si de axa (02.01, 3.3.1), cu lista de valori, sistemul de masura si UM.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.Code, d.Name, d.DataType, d.ValueListId, l.Name AS ValueListName, d.MeasureSystemListId, s.Name AS MeasureSystemListName,
           d.UomId, u.Code AS UomCode, d.SortOrder, d.IsActive, d.RowVersion,
           (SELECT COUNT(*) FROM core.ItemFamily AS f WHERE d.Id IN (f.Axis1AttributeId, f.Axis2AttributeId, f.Axis3AttributeId)) AS AxisFamilies
    FROM core.ItemAttributeDefinition AS d
    LEFT JOIN core.ValueList AS l ON l.Id = d.ValueListId
    LEFT JOIN core.ValueList AS s ON s.Id = d.MeasureSystemListId
    LEFT JOIN core.UnitOfMeasure AS u ON u.Id = d.UomId
    ORDER BY d.IsActive DESC, d.SortOrder, d.Name, d.Id;
END;
