CREATE OR ALTER PROCEDURE sales.usp_PriceChange_Candidates
    @CompanyId         int,
    @PriceListId       int,
    @OnDate            date,
    @SourcePriceListId int = NULL,
    @FilterItemGroupId int = NULL,
    @FilterItemId      int = NULL
AS
BEGIN
    -- Randurile propuse pentru o modificare de pret (02.03, V2 3.3): liniile permanente ale listei in vigoare la data modificarii (pretul vechi e si baza
    -- calculului) sau, la copierea din alta lista, liniile permanente ale listei sursa (baza) cu pretul vechi al listei tinta pe aceeasi tinta si prag.
    -- Filtrul: grupa de articole cu subgrupele ei sau un model. Calculul (procent, suma, rotunjire) il face aplicatia.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM sales.PriceList WHERE Id = @PriceListId AND CompanyId = @CompanyId)
       OR (@SourcePriceListId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.PriceList WHERE Id = @SourcePriceListId AND CompanyId = @CompanyId))
        THROW 52020, N'Lista de prețuri nu există în firmă.', 1;

    DECLARE @Groups TABLE (Id int NOT NULL PRIMARY KEY);
    IF @FilterItemGroupId IS NOT NULL
        WITH Down AS (
            SELECT Id, 1 AS Level FROM core.ItemGroup WHERE Id = @FilterItemGroupId
            UNION ALL
            SELECT g.Id, d.Level + 1 FROM core.ItemGroup AS g JOIN Down AS d ON g.ParentId = d.Id WHERE d.Level < 10
        )
        INSERT INTO @Groups SELECT DISTINCT Id FROM Down;

    DECLARE @Base int = ISNULL(@SourcePriceListId, @PriceListId);

    SELECT x.ItemVariantId, x.ItemId, v.Code AS VariantCode, v.Name AS VariantName, i.Code AS ItemCode, i.Name AS ItemName, x.MinQty,
           CASE WHEN @SourcePriceListId IS NULL THEN x.Price ELSE old.Price END AS OldPrice, x.Price AS BasePrice,
           CASE WHEN @SourcePriceListId IS NULL THEN x.MinPrice ELSE old.MinPrice END AS MinPrice
    FROM sales.PriceListLine AS x
    LEFT JOIN core.ItemVariant AS v ON v.Id = x.ItemVariantId
    JOIN core.Item AS i ON i.Id = COALESCE(x.ItemId, v.ItemId)
    OUTER APPLY (
        SELECT TOP (1) o.Price, o.MinPrice FROM sales.PriceListLine AS o
        WHERE o.PriceListId = @PriceListId AND o.TargetKey = x.TargetKey AND o.MinQty = x.MinQty AND o.IsTemporary = 0
          AND o.ValidFrom <= @OnDate AND (o.ValidTo IS NULL OR o.ValidTo >= @OnDate)
        ORDER BY o.ValidFrom DESC
    ) AS old
    WHERE x.PriceListId = @Base AND x.IsTemporary = 0 AND x.ValidFrom <= @OnDate AND (x.ValidTo IS NULL OR x.ValidTo >= @OnDate)
      AND (@FilterItemGroupId IS NULL OR i.ItemGroupId IN (SELECT Id FROM @Groups))
      AND (@FilterItemId IS NULL OR i.Id = @FilterItemId)
    ORDER BY i.Code, v.Code, x.MinQty;
END;
