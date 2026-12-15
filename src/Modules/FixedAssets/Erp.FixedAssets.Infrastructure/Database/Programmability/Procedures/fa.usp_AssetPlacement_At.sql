CREATE OR ALTER PROCEDURE fa.usp_AssetPlacement_At
    @CompanyId   int,
    @Date        date,
    @AssetId     bigint = NULL,
    @EmployeeId  int = NULL,
    @LocationId  int = NULL
AS
BEGIN
    -- Locul valabil la o data (02.15 M4 6, IAssetPlacementQuery): al unei fise, al fiselor unui responsabil sau ale unei locatii
    -- (selectia in masa a bonului de miscare). La aceeasi data ramane
    -- randul inceput cel mai tarziu (bonul din ziua respectiva). Fisele iesite, compuse sau anulate nu apar pe responsabil sau locatie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id AS AssetId, a.InventoryNumber, a.Name, p.LocationId, p.ResponsibleEmployeeId, p.CostCenterId, p.DepartmentId, p.ValidFrom, p.CustodyId
    FROM fa.Asset AS a
    CROSS APPLY (
        SELECT TOP (1) x.LocationId, x.ResponsibleEmployeeId, x.CostCenterId, x.DepartmentId, x.ValidFrom, x.CustodyId
        FROM fa.AssetPlacement AS x
        WHERE x.AssetId = a.Id AND x.ValidFrom <= @Date AND (x.ValidTo IS NULL OR x.ValidTo >= @Date)
        ORDER BY x.ValidFrom DESC, x.Id DESC
    ) AS p
    WHERE a.CompanyId = @CompanyId AND a.InventoryNumber IS NOT NULL
      AND (@AssetId IS NULL OR a.Id = @AssetId)
      AND (@EmployeeId IS NULL OR p.ResponsibleEmployeeId = @EmployeeId)
      AND (@LocationId IS NULL OR p.LocationId = @LocationId)
      AND (@AssetId IS NOT NULL OR a.Status IN (1, 2, 3, 4))
    ORDER BY a.InventoryNumber;
END;
