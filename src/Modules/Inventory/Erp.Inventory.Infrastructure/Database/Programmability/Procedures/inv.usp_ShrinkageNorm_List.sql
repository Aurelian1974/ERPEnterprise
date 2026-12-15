CREATE OR ALTER PROCEDURE inv.usp_ShrinkageNorm_List
    @CompanyId int
AS
BEGIN
    -- Normele de perisabilitate ale firmei (02.05, S6 3.5), cu articolul sau grupa, cele valabile intai.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT n.Id, n.ItemGroupId, g.Name AS ItemGroupName, n.ItemId, i.Code AS ItemCode, i.Name AS ItemName, n.WarehouseKind, n.[Percent], n.Base,
        n.LegalReference, n.ValidFrom, n.ValidTo, n.RowVersion
    FROM inv.ShrinkageNorm AS n
    LEFT JOIN core.ItemGroup AS g ON g.Id = n.ItemGroupId
    LEFT JOIN core.Item AS i ON i.Id = n.ItemId
    WHERE n.CompanyId = @CompanyId
    ORDER BY CASE WHEN n.ValidTo IS NULL OR n.ValidTo >= CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'E. Europe Standard Time' AS date) THEN 0 ELSE 1 END, ISNULL(i.Code, g.Name), n.ValidFrom DESC;
END;
