CREATE OR ALTER PROCEDURE inv.usp_StockMonthlyBalance_Build
    @CompanyId int,
    @PeriodEnd date,
    @UserId    int
AS
BEGIN
    -- Soldul unei luni (02.05, S7 3.2): soldul initial din luna construita valabila cea mai apropiata dinainte (plus miscarile si ajustarile dintre
    -- ele) sau din tot registrul, rulajele lunii (miscarile pe data miscarii, ajustarile de cost care schimba stocul pe data contabila) si soldul
    -- final. Rescrie luna, o marcheaza valabila. Cheile fara sold si fara rulaj nu se scriu.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @PeriodEnd = EOMONTH(@PeriodEnd);
    DECLARE @Start date = DATEFROMPARTS(YEAR(@PeriodEnd), MONTH(@PeriodEnd), 1);
    DECLARE @Anchor date = (SELECT MAX(PeriodEnd) FROM inv.StockMonthlyPeriod WHERE CompanyId = @CompanyId AND IsStale = 0 AND PeriodEnd < @Start);

    CREATE TABLE #Rows (
        WarehouseId int NOT NULL, DepotId int NULL, ItemVariantId int NOT NULL, LotId int NULL,
        OpeningQty decimal(19,6) NOT NULL, OpeningValue decimal(19,2) NOT NULL, InQty decimal(19,6) NOT NULL, InValue decimal(19,2) NOT NULL,
        OutQty decimal(19,6) NOT NULL, OutValue decimal(19,2) NOT NULL, AdjustValue decimal(19,2) NOT NULL
    );

    INSERT INTO #Rows (WarehouseId, DepotId, ItemVariantId, LotId, OpeningQty, OpeningValue, InQty, InValue, OutQty, OutValue, AdjustValue)
    SELECT WarehouseId, NULLIF(DepotKey, 0), ItemVariantId, NULLIF(LotKey, 0), SUM(OpeningQty), SUM(OpeningValue), SUM(InQty), SUM(InValue), SUM(OutQty),
        SUM(OutValue), SUM(AdjustValue)
    FROM (
        SELECT b.WarehouseId, b.DepotKey, b.ItemVariantId, b.LotKey, b.ClosingQty AS OpeningQty, b.ClosingValue AS OpeningValue, 0 AS InQty, 0 AS InValue,
            0 AS OutQty, 0 AS OutValue, 0 AS AdjustValue
        FROM inv.StockMonthlyBalance AS b WHERE b.CompanyId = @CompanyId AND b.PeriodEnd = @Anchor
        UNION ALL
        SELECT m.WarehouseId, ISNULL(m.DepotId, 0), m.ItemVariantId, ISNULL(m.LotId, 0),
            CASE WHEN m.MovementDate < @Start THEN m.QtyBase ELSE 0 END, CASE WHEN m.MovementDate < @Start THEN m.CostAmount ELSE 0 END,
            CASE WHEN m.MovementDate >= @Start AND m.QtyBase > 0 THEN m.QtyBase ELSE 0 END,
            CASE WHEN m.MovementDate >= @Start AND m.QtyBase > 0 THEN m.CostAmount ELSE 0 END,
            CASE WHEN m.MovementDate >= @Start AND m.QtyBase < 0 THEN -m.QtyBase ELSE 0 END,
            CASE WHEN m.MovementDate >= @Start AND m.QtyBase < 0 THEN -m.CostAmount ELSE 0 END, 0
        FROM inv.StockMovement AS m
        WHERE m.CompanyId = @CompanyId AND m.MovementDate <= @PeriodEnd AND (@Anchor IS NULL OR m.MovementDate > @Anchor)
        UNION ALL
        SELECT a.WarehouseId, ISNULL(a.DepotId, 0), a.ItemVariantId, ISNULL(a.LotId, 0), 0, CASE WHEN a.AccountingDate < @Start THEN a.Amount ELSE 0 END,
            0, 0, 0, 0, CASE WHEN a.AccountingDate >= @Start THEN a.Amount ELSE 0 END
        FROM inv.CostAdjustment AS a
        WHERE a.CompanyId = @CompanyId AND a.InStock = 1 AND a.AccountingDate <= @PeriodEnd AND (@Anchor IS NULL OR a.AccountingDate > @Anchor)
    ) AS x
    GROUP BY WarehouseId, DepotKey, ItemVariantId, LotKey;

    DELETE FROM #Rows WHERE OpeningQty = 0 AND OpeningValue = 0 AND InQty = 0 AND InValue = 0 AND OutQty = 0 AND OutValue = 0 AND AdjustValue = 0;

    DELETE FROM inv.StockMonthlyPeriod WHERE CompanyId = @CompanyId AND PeriodEnd = @PeriodEnd;
    INSERT INTO inv.StockMonthlyPeriod (CompanyId, PeriodEnd, IsStale, BuiltAt, BuiltBy) VALUES (@CompanyId, @PeriodEnd, 0, SYSUTCDATETIME(), @UserId);
    INSERT INTO inv.StockMonthlyBalance (CompanyId, PeriodEnd, WarehouseId, DepotId, ItemVariantId, LotId, OpeningQty, OpeningValue, InQty, InValue, OutQty,
        OutValue, AdjustValue, ClosingQty, ClosingValue)
    SELECT @CompanyId, @PeriodEnd, WarehouseId, DepotId, ItemVariantId, LotId, OpeningQty, OpeningValue, InQty, InValue, OutQty, OutValue, AdjustValue,
        OpeningQty + InQty - OutQty, OpeningValue + InValue - OutValue + AdjustValue
    FROM #Rows;

    SELECT @PeriodEnd AS PeriodEnd, @@ROWCOUNT AS Rows;
END;
