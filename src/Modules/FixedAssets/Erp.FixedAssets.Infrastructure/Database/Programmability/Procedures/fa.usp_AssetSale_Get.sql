CREATE OR ALTER PROCEDURE fa.usp_AssetSale_Get
    @CompanyId  int,
    @Date       date,
    @Assets     fa.AssetIdList READONLY
AS
BEGIN
    -- Fisele cerute de liniile facturii FV-MF (02.15 M5 3.2, pasul M5.3): numarul, denumirea, centrul de cost la @Date si starea; doar ale firmei
    -- (cele lipsa nu apar). Rezervarea si verificarile de iesire le face fa.usp_AssetSale_Reserve.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id AS AssetId, a.InventoryNumber, a.Name,
           (SELECT TOP (1) p.CostCenterId FROM fa.AssetPlacement AS p
            WHERE p.AssetId = a.Id AND p.ValidFrom <= @Date AND (p.ValidTo IS NULL OR p.ValidTo >= @Date) ORDER BY p.ValidFrom DESC) AS CostCenterId,
           a.Status
    FROM @Assets AS s
    JOIN fa.Asset AS a ON a.Id = s.Id AND a.CompanyId = @CompanyId
    ORDER BY a.InventoryNumber;
END;
