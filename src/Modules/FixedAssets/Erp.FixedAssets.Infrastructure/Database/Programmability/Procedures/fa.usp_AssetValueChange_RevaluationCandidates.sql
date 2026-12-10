CREATE OR ALTER PROCEDURE fa.usp_AssetValueChange_RevaluationCandidates
    @CompanyId      int,
    @AssetGroupId   int = NULL,
    @LocationId     int = NULL,
    @CustodyId      int = NULL
AS
BEGIN
    -- Fisele reevaluarii in masa (02.15 M4 3.2, pasul M4.5): in functiune, in conservare sau amortizate complet, din grupa, locul si gestiunea alese
    -- (amplasarea curenta); un filtru lipsa nu restrange. Ordinea numerelor de inventar e ordinea liniilor documentului.
    SET NOCOUNT ON;

    SELECT a.Id AS AssetId, a.InventoryNumber, a.Name
    FROM fa.Asset AS a
    OUTER APPLY (SELECT TOP (1) p.LocationId, p.CustodyId FROM fa.AssetPlacement AS p WHERE p.AssetId = a.Id ORDER BY p.ValidFrom DESC) AS p
    WHERE a.CompanyId = @CompanyId AND a.Status IN (2, 3, 4)
      AND (@AssetGroupId IS NULL OR a.AssetGroupId = @AssetGroupId)
      AND (@LocationId IS NULL OR p.LocationId = @LocationId)
      AND (@CustodyId IS NULL OR p.CustodyId = @CustodyId)
    ORDER BY a.InventoryNumber;
END;
