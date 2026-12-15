CREATE OR ALTER PROCEDURE inv.usp_ConfusableGroup_List
    @CompanyId int
AS
BEGIN
    -- Grupele de sortimente confundabile ale firmei (02.05, S6 3.6) si articolele lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT g.Id, g.Code, g.Name, g.DecisionNo, g.DecisionDate, g.ValidFrom, g.ValidTo, g.RowVersion
    FROM inv.ConfusableGroup AS g
    WHERE g.CompanyId = @CompanyId
    ORDER BY g.Code;

    SELECT x.ConfusableGroupId, x.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName
    FROM inv.ConfusableGroupItem AS x
    JOIN inv.ConfusableGroup AS g ON g.Id = x.ConfusableGroupId AND g.CompanyId = @CompanyId
    JOIN core.ItemVariant AS v ON v.Id = x.ItemVariantId
    ORDER BY x.ConfusableGroupId, v.Code;
END;
