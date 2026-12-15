CREATE OR ALTER PROCEDURE core.usp_CnCode_ReviewList
    @UserId    int,
    @CompanyId int
AS
BEGIN
    -- „Coduri NC8 de revizuit” (02.04 A6 10): articolele stocabile active fara cod (Reason 1), articolele si variantele cu un cod scos din
    -- nomenclator (2, cu inlocuitorii propusi la ultimul import aplicat) sau necunoscut (3).
    -- Doar articolele vizibile utilizatorului in firma din antet (proprietarul, 3.4; aceeasi regula ca usp_Item_Search).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Nodes TABLE (WholeCompany bit NOT NULL, BranchId int NULL, LocationId int NULL);
    INSERT INTO @Nodes (WholeCompany, BranchId, LocationId)
    SELECT WholeCompany, BranchId, LocationId FROM core.fn_UserOwnerNodesInContext(@UserId, @CompanyId, N'Core.Item.View', NULL, NULL);
    DECLARE @AnyNode bit = CASE WHEN EXISTS (SELECT 1 FROM @Nodes) THEN 1 ELSE 0 END;

    WITH Proposals AS (
        SELECT l.Code, l.Replacements, ROW_NUMBER() OVER (PARTITION BY l.Code ORDER BY l.BatchId DESC) AS Rn
        FROM core.NomenclatureImportLine AS l
        JOIN core.NomenclatureImportBatch AS b ON b.Id = l.BatchId AND b.Status = 2
        WHERE l.Nomenclature = 'CN' AND l.ChangeKind = 2 AND l.Kind = 5
    ),
    Rows AS (
        SELECT i.Id AS ItemId, CAST(NULL AS int) AS VariantId, i.Code AS ItemCode, CAST(NULL AS nvarchar(50)) AS VariantCode, i.Name,
               CAST(i.CnCode AS varchar(10)) AS CnCode
        FROM core.Item AS i
        WHERE i.IsActive = 1
          AND ((i.OwnerCompanyId IS NULL AND @AnyNode = 1)
               OR (i.OwnerCompanyId = @CompanyId AND EXISTS (
                    SELECT 1 FROM @Nodes AS n
                    WHERE n.WholeCompany = 1 OR n.BranchId = i.OwnerBranchId OR n.LocationId = i.OwnerLocationId
                       OR (n.BranchId IS NULL AND n.LocationId IS NULL AND i.OwnerBranchId IS NULL AND i.OwnerLocationId IS NULL))))
        UNION ALL
        SELECT v.ItemId, v.Id, i.Code, v.Code, v.Name, v.CnCode
        FROM core.ItemVariant AS v
        JOIN core.Item AS i ON i.Id = v.ItemId
        WHERE v.IsActive = 1 AND v.CnCode IS NOT NULL
          AND ((i.OwnerCompanyId IS NULL AND @AnyNode = 1)
               OR (i.OwnerCompanyId = @CompanyId AND EXISTS (
                    SELECT 1 FROM @Nodes AS n
                    WHERE n.WholeCompany = 1 OR n.BranchId = i.OwnerBranchId OR n.LocationId = i.OwnerLocationId
                       OR (n.BranchId IS NULL AND n.LocationId IS NULL AND i.OwnerBranchId IS NULL AND i.OwnerLocationId IS NULL))))
    )
    SELECT r.ItemId, r.VariantId, r.ItemCode, r.VariantCode, r.Name, r.CnCode,
           CAST(CASE WHEN r.CnCode IS NULL THEN 1 WHEN c.[Key] IS NOT NULL THEN 2 ELSE 3 END AS tinyint) AS Reason,
           p.Replacements AS ProposedCodes
    FROM Rows AS r
    LEFT JOIN core.CnCode AS c ON c.Code = r.CnCode AND c.Kind = 5
    LEFT JOIN Proposals AS p ON p.Code = r.CnCode AND p.Rn = 1
    WHERE (r.CnCode IS NULL AND r.VariantId IS NULL AND EXISTS (SELECT 1 FROM core.Item AS s WHERE s.Id = r.ItemId AND s.IsStockable = 1))
       OR (r.CnCode IS NOT NULL AND (c.[Key] IS NULL OR c.ValidTo IS NOT NULL))
    ORDER BY r.ItemCode, r.VariantCode;
END;
