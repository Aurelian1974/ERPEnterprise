CREATE OR ALTER PROCEDURE fin.usp_WarehouseAccount_List
    @CompanyId  int
AS
BEGIN
    -- Conturile de stoc pe gestiuni ale firmei (C2 3.3, macheta c2-05): gestiunea (dimensiunea WAREHOUSE), contul si daca e prioritar.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT x.Id, x.WarehouseId, d.Code AS WarehouseCode, d.Name AS WarehouseName, x.AccountId, a.Code AS AccountCode, a.Name AS AccountName, x.IsOverride
    FROM fin.WarehouseAccount AS x
    JOIN core.DimensionValue AS d ON d.Id = x.WarehouseId
    JOIN fin.GlAccount AS a ON a.Id = x.AccountId
    WHERE x.CompanyId = @CompanyId
    ORDER BY d.Code;
END;
