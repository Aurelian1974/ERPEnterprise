CREATE OR ALTER PROCEDURE fa.usp_AssetRegister_Get
    @AssetId          bigint = NULL,
    @CompanyId        int = NULL,
    @InventoryNumber  nvarchar(30) = NULL
AS
BEGIN
    -- Rezumatul unei fise pentru alte module (IAssetRegisterQueries, 02.15 M2 6): dupa Id sau dupa numarul de inventar in firma, cu locul curent
    -- (randul din fa.AssetPlacement fara ValidTo).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id, a.CompanyId, a.InventoryNumber, a.Name, a.AssetGroupId, a.ClassificationId, a.Status, a.IntakeDate, a.CommissioningDate,
           p.LocationId, p.ResponsibleEmployeeId, p.CostCenterId, a.ParentAssetId
    FROM fa.Asset AS a
    OUTER APPLY (SELECT TOP (1) x.LocationId, x.ResponsibleEmployeeId, x.CostCenterId
                 FROM fa.AssetPlacement AS x
                 WHERE x.AssetId = a.Id AND x.ValidTo IS NULL
                 ORDER BY x.ValidFrom DESC) AS p
    WHERE (@AssetId IS NOT NULL AND a.Id = @AssetId AND (@CompanyId IS NULL OR a.CompanyId = @CompanyId))
       OR (@AssetId IS NULL AND a.CompanyId = @CompanyId AND a.InventoryNumberKey = UPPER(LTRIM(RTRIM(@InventoryNumber))));
END;
