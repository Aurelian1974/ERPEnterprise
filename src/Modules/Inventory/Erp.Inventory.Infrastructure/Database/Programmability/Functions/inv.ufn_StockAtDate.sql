CREATE OR ALTER FUNCTION inv.ufn_StockAtDate (@CompanyId int, @AtDate date)
RETURNS TABLE
AS
RETURN
    -- Stocul la sfarsitul unei zile (02.05, S7 regula 2), pe gestiune, depozit, varianta si lot: soldul lunar valabil cel mai apropiat dinainte
    -- (sau nimic) plus miscarile (pe data miscarii) si ajustarile de cost care schimba stocul (pe data contabila) de dupa el. Valoarea e costul
    -- scris pe miscari pana atunci (S3); nu se recalculeaza nimic.
    WITH a AS (
        SELECT MAX(PeriodEnd) AS Anchor FROM inv.StockMonthlyPeriod WHERE CompanyId = @CompanyId AND IsStale = 0 AND PeriodEnd <= @AtDate
    )
    SELECT x.WarehouseId, x.DepotKey, x.ItemVariantId, x.LotKey, SUM(x.Qty) AS Qty, SUM(x.Value) AS Value
    FROM (
        SELECT b.WarehouseId, b.DepotKey, b.ItemVariantId, b.LotKey, b.ClosingQty AS Qty, b.ClosingValue AS Value
        FROM inv.StockMonthlyBalance AS b CROSS JOIN a
        WHERE b.CompanyId = @CompanyId AND b.PeriodEnd = a.Anchor
        UNION ALL
        SELECT m.WarehouseId, ISNULL(m.DepotId, 0), m.ItemVariantId, ISNULL(m.LotId, 0), m.QtyBase, m.CostAmount
        FROM inv.StockMovement AS m CROSS JOIN a
        WHERE m.CompanyId = @CompanyId AND m.MovementDate <= @AtDate AND (a.Anchor IS NULL OR m.MovementDate > a.Anchor)
        UNION ALL
        SELECT c.WarehouseId, ISNULL(c.DepotId, 0), c.ItemVariantId, ISNULL(c.LotId, 0), 0, c.Amount
        FROM inv.CostAdjustment AS c CROSS JOIN a
        WHERE c.CompanyId = @CompanyId AND c.InStock = 1 AND c.AccountingDate <= @AtDate AND (a.Anchor IS NULL OR c.AccountingDate > a.Anchor)
    ) AS x
    GROUP BY x.WarehouseId, x.DepotKey, x.ItemVariantId, x.LotKey;
