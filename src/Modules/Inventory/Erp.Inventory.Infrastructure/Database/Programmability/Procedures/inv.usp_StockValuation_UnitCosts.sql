CREATE OR ALTER PROCEDURE inv.usp_StockValuation_UnitCosts
    @CompanyId int,
    @Keys      inv.tt_CostKey READONLY
AS
BEGIN
    -- Costul unitar curent pentru verificarile de marja ale Vanzarilor (02.03, V2 3.9; S3): costul mediu al stocului din gestiune (toate depozitele si
    -- loturile), altfel media variantei in firma, altfel costul standard al modelului. Fara niciun cost, cheia lipseste din raspuns. Doar citire.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT k.WarehouseId, k.ItemVariantId, CAST(c.UnitCost AS decimal(19,6)) AS UnitCost
    FROM (SELECT DISTINCT WarehouseId, ItemVariantId FROM @Keys) AS k
    JOIN core.ItemVariant AS v ON v.Id = k.ItemVariantId
    LEFT JOIN inv.ItemStockSettings AS iss ON iss.CompanyId = @CompanyId AND iss.ItemId = v.ItemId
    CROSS APPLY (SELECT COALESCE(
        (SELECT SUM(s.CostOnHand) / NULLIF(SUM(s.QtyOnHand), 0) FROM inv.Stock AS s
         WHERE s.CompanyId = @CompanyId AND s.WarehouseId = k.WarehouseId AND s.ItemVariantId = k.ItemVariantId AND s.QtyOnHand > 0),
        (SELECT SUM(s.CostOnHand) / NULLIF(SUM(s.QtyOnHand), 0) FROM inv.Stock AS s
         WHERE s.CompanyId = @CompanyId AND s.ItemVariantId = k.ItemVariantId AND s.QtyOnHand > 0),
        iss.StandardCost) AS UnitCost) AS c
    WHERE c.UnitCost IS NOT NULL;
END;
