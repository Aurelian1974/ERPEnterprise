CREATE OR ALTER PROCEDURE sales.usp_PriceChange_Prices
    @CompanyId     int,
    @PriceChangeId int
AS
BEGIN
    -- Preturile noi ale unei modificari aplicate, pentru evenimentul PreturiVanzareModificate (02.03, V2 5.1): lista, felul ei, data si liniile scrise.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.PriceListId, l.Kind, c.EffectiveFrom, x.ItemVariantId, x.ItemId, x.MinQty, x.Price, x.ValidTo
    FROM sales.PriceChange AS c
    JOIN sales.PriceList AS l ON l.Id = c.PriceListId
    JOIN sales.PriceListLine AS x ON x.PriceChangeId = c.Id
    WHERE c.Id = @PriceChangeId AND c.CompanyId = @CompanyId
    ORDER BY x.Id;
END;
