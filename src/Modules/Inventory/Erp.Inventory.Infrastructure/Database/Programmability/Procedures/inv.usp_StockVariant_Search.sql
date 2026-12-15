CREATE OR ALTER PROCEDURE inv.usp_StockVariant_Search
    @CompanyId   int,
    @Search      nvarchar(100) = NULL,
    @WarehouseId int = NULL,
    @Top         int = 30
AS
BEGIN
    -- Alegerea variantei pe linia unui document de stoc (02.05, S2 4.2 pasul 1): variantele active ale modelelor stocabile, cu stocul din gestiunea
    -- aleasa. Textul cautat (escapat pentru LIKE) se imparte in cuvinte; fiecare cuvant trebuie sa apara, in orice ordine, in codul variantei sau in
    -- denumirea variantei ori a articolului, fara majuscule si diacritice (NameSearch, SQL-25): „perma verde 0.5” gaseste „PermaCore Verde 0.5 100”.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Words TABLE (Word nvarchar(100) COLLATE DATABASE_DEFAULT NOT NULL);
    INSERT INTO @Words (Word) SELECT value FROM STRING_SPLIT(@Search, N' ') WHERE value <> N'';

    SELECT TOP (@Top) v.Id, v.Code, v.Name, i.Id AS ItemId, u.Code AS BaseUomCode,
        (SELECT SUM(s.QtyOnHand) FROM inv.Stock AS s WHERE s.WarehouseId = @WarehouseId AND s.ItemVariantId = v.Id AND s.CompanyId = @CompanyId) AS OnHand
    FROM core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    WHERE v.IsActive = 1 AND i.IsStockable = 1 AND i.IsActive = 1
      AND NOT EXISTS (
            SELECT 1 FROM @Words AS w
            WHERE NOT (v.CodeKey LIKE N'%' + UPPER(w.Word) + N'%'
                    OR v.NameSearch LIKE (N'%' + w.Word + N'%') COLLATE Latin1_General_100_CI_AI_SC_UTF8
                    OR i.NameSearch LIKE (N'%' + w.Word + N'%') COLLATE Latin1_General_100_CI_AI_SC_UTF8))
    ORDER BY v.CodeKey;
END;
