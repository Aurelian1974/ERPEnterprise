CREATE OR ALTER PROCEDURE sales.usp_PriceList_Export
    @PriceListId int,
    @OnDate      date
AS
BEGIN
    -- SP-25, exceptie: contract intre module (IPriceListQueries): PriceListQueries.ExportAsync verifica intai lista pe firma (sales.usp_PriceList_Info).
    -- Preturile proprii ale unei liste in vigoare la o data, pe variante (IPriceListQueries.ExportAsync, POS si e-commerce, V2 6): pe aceeasi tinta si
    -- prag castiga linia temporara; liniile de pe model se desfac pe variantele active ale modelului care n-au linie proprie in vigoare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Live AS (
        SELECT x.ItemVariantId, x.ItemId, x.TargetKind, x.MinQty, x.Price, x.ValidFrom, x.ValidTo,
               ROW_NUMBER() OVER (PARTITION BY x.TargetKey, x.MinQty ORDER BY x.IsTemporary DESC, x.ValidFrom DESC) AS Pick
        FROM sales.PriceListLine AS x
        WHERE x.PriceListId = @PriceListId AND x.ValidFrom <= @OnDate AND (x.ValidTo IS NULL OR x.ValidTo >= @OnDate)
    )
    SELECT v.Id AS ItemVariantId, v.Code AS Sku, c.MinQty, c.Price, l.CurrencyCode, l.PricesIncludeVat, c.ValidFrom, c.ValidTo
    FROM Live AS c
    JOIN sales.PriceList AS l ON l.Id = @PriceListId
    JOIN core.ItemVariant AS v ON (c.TargetKind = 1 AND v.Id = c.ItemVariantId)
                               OR (c.TargetKind = 3 AND v.ItemId = c.ItemId AND v.IsActive = 1
                                   AND NOT EXISTS (SELECT 1 FROM Live AS own WHERE own.Pick = 1 AND own.ItemVariantId = v.Id))
    WHERE c.Pick = 1
    ORDER BY v.Code, c.MinQty;
END;
