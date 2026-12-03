CREATE OR ALTER PROCEDURE purch.usp_Analysis_Dependency
    @CompanyId int,
    @From      date,
    @To        date
AS
BEGIN
    -- Dependenta de furnizor (02.04 A7 3.7): variantele la care un singur furnizor are peste SingleSourceSharePct din cheltuiala perioadei, cu alternativele din
    -- catalogul furnizorilor (A1).
    SET NOCOUNT ON;

    DECLARE @Share decimal(9,4) = ISNULL((SELECT SingleSourceSharePct FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId), 80);

    WITH S AS (
        SELECT ItemVariantId, PartnerId, SUM(CASE WHEN FactType = 3 THEN ValueRon ELSE -ValueRon END) AS Spend
        FROM purch.vw_PurchaseFact
        WHERE CompanyId = @CompanyId AND FactType IN (3, 5) AND FactDate BETWEEN @From AND @To AND ItemVariantId IS NOT NULL
        GROUP BY ItemVariantId, PartnerId
    ), T AS (
        SELECT ItemVariantId, PartnerId, Spend, SUM(Spend) OVER (PARTITION BY ItemVariantId) AS Total,
               ROW_NUMBER() OVER (PARTITION BY ItemVariantId ORDER BY Spend DESC) AS Rn
        FROM S
    )
    SELECT t.ItemVariantId, CONCAT(v.Code, N' · ', v.Name) AS VariantLabel, t.PartnerId, p.Name AS PartnerName, t.Spend AS SupplierSpendRon, t.Total AS TotalSpendRon,
           CONVERT(decimal(9,2), t.Spend * 100 / t.Total) AS SharePct,
           (SELECT COUNT(DISTINCT si.PartnerId) FROM purch.SupplierItem AS si WHERE si.CompanyId = @CompanyId AND si.ItemVariantId = t.ItemVariantId AND si.IsActive = 1
              AND si.PartnerId <> t.PartnerId) AS Alternatives
    FROM T AS t JOIN core.ItemVariant AS v ON v.Id = t.ItemVariantId JOIN core.Partner AS p ON p.Id = t.PartnerId
    WHERE t.Rn = 1 AND t.Total > 0 AND t.Spend * 100 / t.Total > @Share
    ORDER BY t.Total DESC;
END;
GO
