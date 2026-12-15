CREATE OR ALTER PROCEDURE inv.usp_RetailPriceChange_Targets
    @CompanyId   int,
    @PriceListId int,
    @ItemIds     inv.IdList READONLY
AS
BEGIN
    -- Tintele documentelor MP cerute de Vanzari (02.03, V2 3.3; S3 3.7): gestiunile active la pret cu amanuntul ale firmei legate de lista si
    -- variantele active ale modelelor cu pret pe model.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT w.Id
    FROM inv.Warehouse AS w
    WHERE w.CompanyId = @CompanyId AND w.RetailPriceListId = @PriceListId AND w.ValuationBasis = 2 AND w.IsActive = 1
    ORDER BY w.Id;

    SELECT v.Id, v.ItemId
    FROM core.ItemVariant AS v
    JOIN @ItemIds AS i ON i.Id = v.ItemId
    WHERE v.IsActive = 1
    ORDER BY v.ItemId, v.Id;
END;
