CREATE OR ALTER PROCEDURE core.usp_ItemFamily_List
AS
BEGIN
    -- Familiile de articole cu axele (denumiri), numarul de articole (active) din fiecare si cate dintre ele urmeaza codul familiei (CnCodeOverridden = 0).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT f.Id, f.Code, f.Name, f.CnCode, f.IsActive,
           (SELECT COUNT(*) FROM core.Item AS i WHERE i.ItemFamilyId = f.Id AND i.IsActive = 1) AS ActiveItems,
           (SELECT COUNT(*) FROM core.Item AS i WHERE i.ItemFamilyId = f.Id AND i.IsActive = 1 AND i.CnCodeOverridden = 0) AS FollowingItems, f.RowVersion,
           CONCAT_WS(N' / ', a1.Name, a2.Name, a3.Name) AS Axes, f.VariantCreationMode, CAST(CASE WHEN f.LockedAt IS NULL THEN 0 ELSE 1 END AS bit) AS IsLocked
    FROM core.ItemFamily AS f
    LEFT JOIN core.ItemAttributeDefinition AS a1 ON a1.Id = f.Axis1AttributeId
    LEFT JOIN core.ItemAttributeDefinition AS a2 ON a2.Id = f.Axis2AttributeId
    LEFT JOIN core.ItemAttributeDefinition AS a3 ON a3.Id = f.Axis3AttributeId
    ORDER BY f.IsActive DESC, f.Name, f.Id;
END;
