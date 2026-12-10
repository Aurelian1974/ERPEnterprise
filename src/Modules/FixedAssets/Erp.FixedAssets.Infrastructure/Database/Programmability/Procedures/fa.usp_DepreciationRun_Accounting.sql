CREATE OR ALTER PROCEDURE fa.usp_DepreciationRun_Accounting
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Componentele contarii fisei AML (02.15 M3 3.2, 4.1; pasul M3.5): numai regimul BOOK, liniile REGULAR si CATCH_UP, pe grupa si centru de cost
    -- (DepreciationPostingDetail = 1) sau pe fisa (= 2). Le folosesc AmortizareCalculata si AmortizareStornata (cu semn opus).
    SET NOCOUNT ON;

    DECLARE @PerAsset bit = CASE WHEN ISNULL((SELECT DepreciationPostingDetail FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId), 1) = 2
                                 THEN 1 ELSE 0 END;

    SELECT l.AssetGroupId, l.CostCenterId, CASE WHEN @PerAsset = 1 THEN l.AssetId END AS AssetId,
           CASE WHEN @PerAsset = 1 THEN a.InventoryNumber END AS InventoryNumber, SUM(l.Amount) AS Amount
    FROM fa.DepreciationRunLine AS l
    JOIN fa.DepreciationRun AS r ON r.Id = l.DepreciationRunId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE l.DepreciationRunId = @Id AND r.CompanyId = @CompanyId AND l.BookCode = 'BOOK' AND l.LineKind IN ('REGULAR', 'CATCH_UP')
    GROUP BY l.AssetGroupId, l.CostCenterId, CASE WHEN @PerAsset = 1 THEN l.AssetId END, CASE WHEN @PerAsset = 1 THEN a.InventoryNumber END
    HAVING SUM(l.Amount) <> 0
    ORDER BY l.AssetGroupId, l.CostCenterId, CASE WHEN @PerAsset = 1 THEN a.InventoryNumber END;
END;
