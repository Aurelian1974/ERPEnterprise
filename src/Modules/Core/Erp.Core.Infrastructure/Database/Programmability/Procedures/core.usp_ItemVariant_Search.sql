CREATE OR ALTER PROCEDURE core.usp_ItemVariant_Search
    @Search      nvarchar(400) = NULL,
    @IsStockable bit = NULL,
    @UserId      int,
    @CompanyId   int,
    @Top         int = 30
AS
BEGIN
    -- Alegerea variantei unui articol acolo unde conteaza si articolele nestocabile (de cheltuiala, servicii): potrivirea liniilor din e-Factura,
    -- catalogul si conditiile furnizorului (R312). Pe documentele de stoc se foloseste inv.usp_StockVariant_Search (numai stocabile, cu stocul).
    -- @IsStockable: NULL toate, 1 numai stocabile, 0 numai nestocabile. Numai variantele active ale articolelor active.
    -- Textul cautat (escapat pentru LIKE) se imparte in cuvinte; fiecare trebuie sa apara, in orice ordine, in codul variantei sau in denumirea
    -- variantei ori a articolului, fara majuscule si diacritice (NameSearch, SQL-25).
    -- Doar articolele vizibile utilizatorului in firma din antet (proprietarul, 3.4; aceeasi regula ca usp_Item_Search).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Nodes TABLE (WholeCompany bit NOT NULL, BranchId int NULL, LocationId int NULL);
    INSERT INTO @Nodes (WholeCompany, BranchId, LocationId)
    SELECT WholeCompany, BranchId, LocationId FROM core.fn_UserOwnerNodesInContext(@UserId, @CompanyId, N'Core.Item.View', NULL, NULL);
    DECLARE @AnyNode bit = CASE WHEN EXISTS (SELECT 1 FROM @Nodes) THEN 1 ELSE 0 END;

    DECLARE @Words TABLE (Word nvarchar(400) COLLATE DATABASE_DEFAULT NOT NULL);
    INSERT INTO @Words (Word) SELECT value FROM STRING_SPLIT(@Search, N' ') WHERE value <> N'';

    SELECT TOP (@Top) v.Id, v.Code, v.Name, i.Id AS ItemId, u.Code AS BaseUomCode, i.IsStockable
    FROM core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    WHERE v.IsActive = 1 AND i.IsActive = 1
      AND (@IsStockable IS NULL OR i.IsStockable = @IsStockable)
      AND ((i.OwnerCompanyId IS NULL AND @AnyNode = 1)
           OR (i.OwnerCompanyId = @CompanyId AND EXISTS (
                SELECT 1 FROM @Nodes AS n
                WHERE n.WholeCompany = 1 OR n.BranchId = i.OwnerBranchId OR n.LocationId = i.OwnerLocationId
                   OR (n.BranchId IS NULL AND n.LocationId IS NULL AND i.OwnerBranchId IS NULL AND i.OwnerLocationId IS NULL))))
      AND NOT EXISTS (
            SELECT 1 FROM @Words AS w
            WHERE NOT (v.CodeKey LIKE N'%' + UPPER(w.Word) + N'%'
                    OR v.NameSearch LIKE (N'%' + w.Word + N'%') COLLATE Latin1_General_100_CI_AI_SC_UTF8
                    OR i.NameSearch LIKE (N'%' + w.Word + N'%') COLLATE Latin1_General_100_CI_AI_SC_UTF8))
    ORDER BY v.CodeKey;
END;
