CREATE OR ALTER PROCEDURE core.usp_ItemFamily_Get
    @Id int
AS
BEGIN
    -- Familia cu axele, modul de creare a variantelor, sabloanele, atributele ei, nivelurile arborelui de stoc si valorile implicite (02.01, 3.3.1; A3).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT f.Id, f.Code, f.Name, f.CnCode, f.IsActive, f.RowVersion,
           f.Axis1AttributeId, f.Axis2AttributeId, f.Axis3AttributeId, f.VariantCreationMode, f.CollapseSingleGroup, f.NameTemplate, f.SkuTemplate, f.LockedAt,
           (SELECT COUNT(*) FROM core.Item AS i WHERE i.ItemFamilyId = f.Id AND i.IsActive = 1) AS ActiveItems,
           (SELECT COUNT(*) FROM core.Item AS i WHERE i.ItemFamilyId = f.Id AND i.IsActive = 1 AND i.CnCodeOverridden = 0) AS FollowingItems
    FROM core.ItemFamily AS f WHERE f.Id = @Id;
    IF @@ROWCOUNT = 0
        THROW 50072, N'Familia nu există.', 1;

    SELECT fa.AttributeId, fa.SortOrder, fa.IsRequired, fa.TemplateCode FROM core.ItemFamilyAttribute AS fa WHERE fa.ItemFamilyId = @Id ORDER BY fa.SortOrder, fa.Id;
    SELECT s.[Level], s.Slot, s.Source, s.GroupDepth FROM core.ItemFamilyStockLevel AS s WHERE s.ItemFamilyId = @Id ORDER BY s.[Level];
    SELECT d.Slot, d.ValueId FROM core.ItemFamilyDefaultValue AS d WHERE d.ItemFamilyId = @Id ORDER BY d.Slot, d.ValueId;
END;
