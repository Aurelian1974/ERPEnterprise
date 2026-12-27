CREATE OR ALTER FUNCTION core.fn_ItemModel_Palette (@ItemId int)
RETURNS TABLE
AS
RETURN
    -- Valorile propuse ale modelului unui articol (02.01, 3.3.1, regula 7), pe fiecare axa a familiei: paleta celei mai apropiate grupe de articole care are
    -- valori active in lista axei, urcand in arbore; fara ea, valorile implicite ale familiei. O valoare dezactivata nu se propune. Folosita de ecranul
    -- modelului (usp_ItemModel_Get) si de salvarea cu valorile implicite (usp_ItemModel_Save).
    -- Cifrele (SP-29): Slot 1, 2, 3 = axele familiei, in ordinea Axis1-Axis3AttributeId; Dist 0 = grupa articolului, 1 = parintele ei; 50 = garda (SP-23).
    WITH Chain AS (
        SELECT g.Id, g.ParentId, 0 AS Dist FROM core.ItemGroup AS g JOIN core.Item AS i ON i.ItemGroupId = g.Id WHERE i.Id = @ItemId
        UNION ALL
        SELECT p.Id, p.ParentId, c.Dist + 1 FROM core.ItemGroup AS p JOIN Chain AS c ON p.Id = c.ParentId WHERE c.Dist < 50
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
    FROM core.ItemFamilyDefaultValue AS d
    JOIN core.Item AS i ON i.ItemFamilyId = d.ItemFamilyId
    JOIN core.ValueListValue AS v ON v.Id = d.ValueId AND v.IsActive = 1
    WHERE i.Id = @ItemId AND NOT EXISTS (SELECT 1 FROM Palette AS p WHERE p.Slot = d.Slot);
