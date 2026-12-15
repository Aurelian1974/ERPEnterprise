CREATE OR ALTER PROCEDURE fin.usp_ItemGroupAccount_List
    @CompanyId  int
AS
BEGIN
    -- Conturile pe grupe de articole ale firmei (C2 3.3, macheta c2-05), cu grupa si contul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT x.Id, x.ItemGroupId, g.Code AS ItemGroupCode, g.Name AS ItemGroupName, x.AccountKey, x.AccountId, a.Code AS AccountCode, a.Name AS AccountName
    FROM fin.ItemGroupAccount AS x
    JOIN core.ItemGroup AS g ON g.Id = x.ItemGroupId
    JOIN fin.GlAccount AS a ON a.Id = x.AccountId
    WHERE x.CompanyId = @CompanyId
    ORDER BY g.Code, x.AccountKey;
END;
