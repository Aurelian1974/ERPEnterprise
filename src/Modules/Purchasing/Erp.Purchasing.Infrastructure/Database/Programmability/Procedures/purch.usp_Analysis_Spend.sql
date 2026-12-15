CREATE OR ALTER PROCEDURE purch.usp_Analysis_Spend
    @CompanyId int,
    @From      date,
    @To        date,
    @GroupBy   tinyint,
    @BuyerId   int = NULL
AS
BEGIN
    -- Cheltuiala pe perioada (02.04 A7 3.7), din vw_PurchaseFact: facturat minus creditat, pe furnizor (@GroupBy 1) sau pe varianta (2, cu numarul de furnizori).
    -- Clasa ABC si procentul cumulat le calculeaza aplicatia. @BuyerId: doar furnizorii atribuiti achizitorului (BuyerDataScope).
    -- Pe furnizorul si varianta efective (N5.7): ale celor unite se aduna la cele pastrate (core.v_PartnerEffective, core.v_ItemVariantEffective).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH F AS (
        SELECT f.CompanyId, f.FactType, f.FactDate, f.ValueRon, f.QtyBase, f.FullCostRon, f.DocType, f.DocId,
               COALESCE(pe.EffectivePartnerId, f.PartnerId) AS PartnerId, COALESCE(ve.EffectiveItemVariantId, f.ItemVariantId) AS ItemVariantId
        FROM purch.vw_PurchaseFact AS f
        LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = f.PartnerId
        LEFT JOIN core.v_ItemVariantEffective AS ve ON ve.ItemVariantId = f.ItemVariantId)
    SELECT CASE WHEN @GroupBy = 1 THEN f.PartnerId ELSE f.ItemVariantId END AS [Key],
           CASE WHEN @GroupBy = 1 THEN MAX(p.Name) ELSE MAX(CONCAT(v.Code, N' · ', v.Name)) END AS Label,
           SUM(CASE WHEN f.FactType = 3 THEN f.ValueRon ELSE -f.ValueRon END) AS SpendRon,
           SUM(CASE WHEN f.FactType = 3 THEN f.QtyBase ELSE -f.QtyBase END) AS QtyBase,
           COUNT(DISTINCT f.PartnerId) AS Suppliers
    FROM F AS f
    JOIN core.Partner AS p ON p.Id = f.PartnerId
    LEFT JOIN core.ItemVariant AS v ON v.Id = f.ItemVariantId
    WHERE f.CompanyId = @CompanyId AND f.FactType IN (3, 5) AND f.FactDate BETWEEN @From AND @To
      AND (@GroupBy = 1 OR f.ItemVariantId IS NOT NULL)
      AND (@BuyerId IS NULL OR EXISTS (SELECT 1 FROM purch.BuyerAssignment AS b WHERE b.CompanyId = @CompanyId AND b.UserId = @BuyerId AND b.PartnerId = f.PartnerId))
    GROUP BY CASE WHEN @GroupBy = 1 THEN f.PartnerId ELSE f.ItemVariantId END
    HAVING SUM(CASE WHEN f.FactType = 3 THEN f.ValueRon ELSE -f.ValueRon END) <> 0
    ORDER BY SpendRon DESC;
END;
GO
