CREATE OR ALTER PROCEDURE fa.usp_AssetReport_WarrantyExpiring
    @CompanyId  int,
    @Today      date,
    @Days       int = 60
AS
BEGIN
    -- Raportul „Garantii care expira” (02.15 M2 10; pasul M2.7f): fisele active (starea 1–4) cu garantia furnizorului intre azi si azi + @Days (implicit 60),
    -- cu furnizorul, locul curent si responsabilul; cele care expira primele, intai.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id, a.InventoryNumber, a.Name, g.Code AS AssetGroupCode, a.SerialNumber, a.WarrantyUntil, DATEDIFF(DAY, @Today, a.WarrantyUntil) AS DaysLeft,
           sp.Name AS SupplierName, l.Name AS LocationName, CASE WHEN e.Id IS NOT NULL THEN CONCAT(e.FirstName, N' ', e.LastName) END AS ResponsibleName
    FROM fa.Asset AS a
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN core.Partner AS sp ON sp.Id = a.SupplierPartnerId
    OUTER APPLY (SELECT TOP (1) p.LocationId, p.ResponsibleEmployeeId FROM fa.AssetPlacement AS p WHERE p.AssetId = a.Id AND p.ValidTo IS NULL) AS pl
    LEFT JOIN core.Location AS l ON l.Id = pl.LocationId
    LEFT JOIN core.Employee AS e ON e.Id = pl.ResponsibleEmployeeId
    WHERE a.CompanyId = @CompanyId AND a.Status IN (1, 2, 3, 4) AND a.WarrantyUntil BETWEEN @Today AND DATEADD(DAY, @Days, @Today)
    ORDER BY a.WarrantyUntil, a.InventoryNumberKey;
END;
