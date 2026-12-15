CREATE OR ALTER PROCEDURE sales.usp_PriceList_List
    @CompanyId int,
    @Id        int = NULL,
    @PartnerId int = NULL,
    @Today     date
AS
BEGIN
    -- Listele de preturi ale firmei (02.03, V2 3.1; macheta v2-01), sau una singura (@Id), sau listele proprii ale unui partener (@PartnerId).
    -- LineCount: liniile in vigoare azi; CustomerCount: clientii cu lista in conditii; GroupCount: grupele comerciale; ChildCount: listele copil.
    -- IsUsed: lista are linii, modificari sau e folosita (codul nu se mai schimba, 52014).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id, l.Code, l.Name, l.Kind, l.CurrencyCode, l.PricesIncludeVat, l.ParentPriceListId, p.Code AS ParentCode, l.ParentAdjustPct,
           l.RoundingRuleId, r.Code AS RoundingCode, l.PrecisionPolicyId, l.RequiresApproval, l.ValidFrom, l.ValidTo, l.PartnerId,
           pa.Name AS PartnerName, l.IsDefault, l.IsActive, l.Notes,
           (SELECT COUNT(*) FROM sales.PriceListLine AS x
            WHERE x.PriceListId = l.Id AND x.ValidFrom <= @Today AND (x.ValidTo IS NULL OR x.ValidTo >= @Today)) AS LineCount,
           (SELECT COUNT(*) FROM sales.CustomerTerms AS t WHERE t.CompanyId = l.CompanyId AND t.PriceListId = l.Id) AS CustomerCount,
           (SELECT COUNT(*) FROM sales.CustomerGroup AS g WHERE g.PriceListId = l.Id) AS GroupCount,
           (SELECT COUNT(*) FROM sales.PriceList AS c WHERE c.ParentPriceListId = l.Id) AS ChildCount,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM sales.PriceListLine AS x WHERE x.PriceListId = l.Id)
                       OR EXISTS (SELECT 1 FROM sales.PriceChange AS c WHERE c.PriceListId = l.Id OR c.SourcePriceListId = l.Id)
                       OR EXISTS (SELECT 1 FROM sales.CustomerTerms AS t WHERE t.PriceListId = l.Id)
                       OR EXISTS (SELECT 1 FROM sales.CustomerGroup AS g WHERE g.PriceListId = l.Id)
                       OR EXISTS (SELECT 1 FROM sales.PriceList AS c WHERE c.ParentPriceListId = l.Id) THEN 1 ELSE 0 END AS bit) AS IsUsed,
           l.RowVersion
    FROM sales.PriceList AS l
    LEFT JOIN sales.PriceList AS p ON p.Id = l.ParentPriceListId
    LEFT JOIN sales.PriceRoundingRule AS r ON r.Id = l.RoundingRuleId
    LEFT JOIN core.Partner AS pa ON pa.Id = l.PartnerId
    WHERE l.CompanyId = @CompanyId
      AND (@Id IS NULL OR l.Id = @Id)
      AND (@PartnerId IS NULL OR l.PartnerId = @PartnerId)
    ORDER BY l.IsActive DESC, CASE WHEN l.PartnerId IS NULL THEN 0 ELSE 1 END, l.CodeKey;
END;
