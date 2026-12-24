CREATE OR ALTER PROCEDURE inv.usp_Item_Merge
    @KeptItemId   int,
    @MergedItemId int,
    @UserId       int
AS
BEGIN
    -- SP-25, exceptie: unificarea unui nomenclator comun muta randurile din toate firmele.
    -- Consumatorul ArticolUnificat in Stocuri (02.01, 3.6 punctul 7, decizia D6; N5.5): unificarea a fost refuzata daca articolul unit avea stoc sau
    -- rezervari (inv.usp_Item_MergeCheck, N5.3); aici trec pe pastrat liniile fara lot ale documentelor de stoc ciorna, de pe varianta implicita,
    -- daca UM-ul liniei exista la pastrat cu acelasi factor, si regulile de valabilitate pe partener fara dublura pastratului. Setarile de stoc ale
    -- pastratului raman; ale celui unit raman pe el (inactiv). Idempotent.
    -- Cifrele (SP-29): Status = 1 ciorna.
    -- Filtrul pe firme (core.Company) lasa cautarea pe indecsii (CompanyId, articol) (SQL-16c, migrarea 2026.12.287).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @K int = @KeptItemId, @M int = @MergedItemId, @Now datetime2(3) = SYSUTCDATETIME();
    -- Variantele implicite (fara axe); variantele cu axe ale celui unit nu au pereche si raman pe el.
    DECLARE @KV int = (SELECT Id FROM core.ItemVariant WHERE ItemId = @K AND Axis1ValueId IS NULL);
    DECLARE @MV int = (SELECT Id FROM core.ItemVariant WHERE ItemId = @M AND Axis1ValueId IS NULL);
    DECLARE @SameBase bit = CASE WHEN (SELECT BaseUomId FROM core.Item WHERE Id = @K) = (SELECT BaseUomId FROM core.Item WHERE Id = @M) THEN 1 ELSE 0 END;

    -- UM-urile cu acelasi factor la ambele articole: numai liniile in aceste UM se muta (cantitatea de baza ramane aceeasi).
    CREATE TABLE #Uom (UomId int NOT NULL PRIMARY KEY);
    IF @SameBase = 1
        INSERT INTO #Uom (UomId)
        SELECT m.UomId
        FROM core.v_ItemUom AS m
        JOIN core.v_ItemUom AS k ON k.ItemId = @K AND k.UomId = m.UomId AND k.FactorToBase = m.FactorToBase
        WHERE m.ItemId = @M;

    IF @KV IS NOT NULL AND @MV IS NOT NULL
        UPDATE l SET ItemVariantId = @KV FROM inv.StockDocumentLine AS l JOIN inv.StockDocument AS d ON d.Id = l.DocumentId
        WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.LotId IS NULL AND l.UomId IN (SELECT UomId FROM #Uom);

    UPDATE r SET ItemId = @K, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM inv.PartnerShelfLifeRule AS r
    WHERE r.CompanyId IN (SELECT Id FROM core.Company) AND r.ItemId = @M
      AND NOT EXISTS (SELECT 1 FROM inv.PartnerShelfLifeRule AS k WHERE k.CompanyId = r.CompanyId AND k.PartnerId = r.PartnerId AND k.ItemId = @K);
END;
