CREATE OR ALTER PROCEDURE core.usp_ItemGroupPalette_Get
    @ItemGroupId int
AS
BEGIN
    -- Paleta grupei de articole (02.01, 3.3.1): valorile implicite ale modelelor din grupa, cu lista lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.ItemGroup WHERE Id = @ItemGroupId)
        THROW 50027, N'Grupa de articole nu există.', 1;

    SELECT gv.ValueId, v.ValueListId, l.Name AS ValueListName, v.Code, v.Name, v.ColorHex
    FROM core.ItemGroupDefaultValue AS gv
    JOIN core.ValueListValue AS v ON v.Id = gv.ValueId
    JOIN core.ValueList AS l ON l.Id = v.ValueListId
    WHERE gv.ItemGroupId = @ItemGroupId
    ORDER BY l.Name, v.SortOrder, v.Name;
END;
