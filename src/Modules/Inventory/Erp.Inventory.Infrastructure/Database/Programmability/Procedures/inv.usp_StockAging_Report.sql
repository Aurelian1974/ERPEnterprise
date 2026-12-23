CREATE OR ALTER PROCEDURE inv.usp_StockAging_Report
    @CompanyId      int,
    @AtDate         date,
    @WarehouseId    int = NULL,
    @ItemVariantId  int = NULL,
    @NoMovementDays smallint = NULL
AS
BEGIN
    -- Vechimea stocului curent (02.05, S7 3.4; macheta s7-02) pe gestiune, varianta si lot, varsta socotita la @AtDate:
    --   FIFO, LIFO, identificare directa: straturile de cost ramase (S3; la transfer stratul pastreaza data intrarii initiale);
    --   CMP: cantitatea ramasa e considerata din intrarile cele mai noi ale cheii (aproximare declarata), la costul mediu al cheii.
    -- „Fara miscare” = nicio iesire (vanzare, consum, transfer, descarcare) de peste NoMovementDays zile, iar fara nicio iesire, cea mai veche
    -- bucata mai veche de atat. Custodia nu intra. Seturi: 1 intervalele, 2 cheile, 3 cheile pe intervale.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Valoarea unei bucati la CMP (valoare x cantitate / stoc): deimpartitul e adus la decimal(13,2) x decimal(16,6), ca raportul sa ajunga la functia
    -- de rotunjire cu 10 zecimale, nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca inainte, fara
    -- eroarea 8115.

    DECLARE @Days smallint = ISNULL(@NoMovementDays, ISNULL((SELECT NoMovementDays FROM inv.StockSettings WHERE CompanyId = @CompanyId), 180));
    DECLARE @DefaultMethod tinyint = ISNULL((SELECT DefaultValuationMethod FROM inv.StockSettings WHERE CompanyId = @CompanyId), 2);

    CREATE TABLE #b (FromDays smallint PRIMARY KEY, ToDays smallint NULL, DepreciationPct decimal(5,2) NOT NULL);
    INSERT INTO #b EXEC inv.usp_AgingBucket_Get @CompanyId = @CompanyId;

    CREATE TABLE #k (WarehouseId int NOT NULL, DepotKey int NOT NULL, ItemVariantId int NOT NULL, LotKey int NOT NULL, Method tinyint NOT NULL,
        Qty decimal(19,6) NOT NULL, Value decimal(19,2) NOT NULL, PRIMARY KEY (WarehouseId, DepotKey, ItemVariantId, LotKey));
    INSERT INTO #k
    SELECT s.WarehouseId, s.DepotKey, s.ItemVariantId, s.LotKey, ISNULL(iss.ValuationMethod, @DefaultMethod), s.QtyOnHand, s.CostOnHand
    FROM inv.Stock AS s
    JOIN inv.Warehouse AS w ON w.Id = s.WarehouseId
    JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId
    LEFT JOIN inv.ItemStockSettings AS iss ON iss.CompanyId = @CompanyId AND iss.ItemId = v.ItemId
    WHERE s.CompanyId = @CompanyId AND s.QtyOnHand > 0 AND w.Kind <> 4
      AND (@WarehouseId IS NULL OR s.WarehouseId = @WarehouseId) AND (@ItemVariantId IS NULL OR s.ItemVariantId = @ItemVariantId);

    CREATE TABLE #p (WarehouseId int NOT NULL, ItemVariantId int NOT NULL, LotKey int NOT NULL, PieceDate date NOT NULL, Qty decimal(19,6) NOT NULL,
        Value decimal(19,2) NOT NULL);

    -- Straturile ramase (FIFO, LIFO, identificare directa).
    INSERT INTO #p
    SELECT l.WarehouseId, l.ItemVariantId, l.LotKey, l.LayerDate, l.QtyRemaining, l.ValueRemaining
    FROM inv.CostLayer AS l
    JOIN #k AS k ON k.WarehouseId = l.WarehouseId AND k.DepotKey = l.DepotKey AND k.ItemVariantId = l.ItemVariantId AND k.LotKey = l.LotKey
    WHERE k.Method <> 2 AND l.IsNegative = 0 AND l.QtyRemaining > 0;

    -- CMP: intrarile cele mai noi acopera cantitatea ramasa; restul neacoperit merge la cea mai veche intrare (sau la @AtDate).
    WITH r AS (
        SELECT k.WarehouseId, k.DepotKey, k.ItemVariantId, k.LotKey, k.Qty AS OnHand, k.Value AS OnHandValue, m.MovementDate, m.QtyBase,
            SUM(m.QtyBase) OVER (PARTITION BY k.WarehouseId, k.DepotKey, k.ItemVariantId, k.LotKey ORDER BY m.MovementDate DESC, m.PostingSeq DESC
                ROWS UNBOUNDED PRECEDING) AS Cum
        FROM #k AS k
        JOIN inv.StockMovement AS m ON m.WarehouseId = k.WarehouseId AND ISNULL(m.DepotId, 0) = k.DepotKey AND m.ItemVariantId = k.ItemVariantId
            AND m.LotKey = k.LotKey
        WHERE k.Method = 2 AND m.CompanyId = @CompanyId AND m.QtyBase > 0 AND m.ReversalOfId IS NULL AND m.MovementDate <= @AtDate
    ),
    pieces AS (
        SELECT WarehouseId, ItemVariantId, LotKey, MovementDate, OnHand, OnHandValue,
            CASE WHEN Cum <= OnHand THEN QtyBase WHEN Cum - QtyBase < OnHand THEN OnHand - (Cum - QtyBase) ELSE 0 END AS Qty
        FROM r
    )
    INSERT INTO #p
    SELECT WarehouseId, ItemVariantId, LotKey, MovementDate, Qty, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(ISNULL(TRY_CAST(OnHandValue AS decimal(13,2)) * TRY_CAST(Qty AS decimal(16,6)) / OnHand, OnHandValue * Qty / OnHand), @AmountDecimals, @RoundingMode) AS rnd)
    FROM pieces
    WHERE Qty > 0;

    -- Ce nu acopera bucatile (cantitate fara intrari la CMP, valoare din ajustarile de cost ale cheii, rotunjiri) merge la cea mai veche bucata
    -- (cantitatea) si la cea mai noua (valoarea), ca totalurile sa fie stocul si valoarea lui.
    CREATE TABLE #c (WarehouseId int NOT NULL, ItemVariantId int NOT NULL, LotKey int NOT NULL, Qty decimal(19,6) NOT NULL, Value decimal(19,2) NOT NULL,
        PieceQty decimal(19,6) NOT NULL, PieceValue decimal(19,2) NOT NULL, FirstDate date NULL, LastDate date NULL);
    INSERT INTO #c
    SELECT k.WarehouseId, k.ItemVariantId, k.LotKey, k.Qty, k.Value, ISNULL(p.Qty, 0), ISNULL(p.Value, 0), p.FirstDate, p.LastDate
    FROM (SELECT WarehouseId, ItemVariantId, LotKey, SUM(Qty) AS Qty, SUM(Value) AS Value FROM #k GROUP BY WarehouseId, ItemVariantId, LotKey) AS k
    LEFT JOIN (SELECT WarehouseId, ItemVariantId, LotKey, SUM(Qty) AS Qty, SUM(Value) AS Value, MIN(PieceDate) AS FirstDate, MAX(PieceDate) AS LastDate
               FROM #p GROUP BY WarehouseId, ItemVariantId, LotKey) AS p
        ON p.WarehouseId = k.WarehouseId AND p.ItemVariantId = k.ItemVariantId AND p.LotKey = k.LotKey;

    INSERT INTO #p
    SELECT WarehouseId, ItemVariantId, LotKey, ISNULL(FirstDate, @AtDate), Qty - PieceQty, 0 FROM #c WHERE Qty > PieceQty;
    INSERT INTO #p
    SELECT WarehouseId, ItemVariantId, LotKey, ISNULL(LastDate, @AtDate), 0, Value - PieceValue FROM #c WHERE Value <> PieceValue;

    CREATE TABLE #o (WarehouseId int NOT NULL, ItemVariantId int NOT NULL, LastIssueDate date NULL, PRIMARY KEY (WarehouseId, ItemVariantId));
    INSERT INTO #o
    SELECT k.WarehouseId, k.ItemVariantId,
        (SELECT MAX(m.MovementDate) FROM inv.StockMovement AS m JOIN inv.MovementType AS t ON t.Id = m.MovementTypeId
         WHERE m.WarehouseId = k.WarehouseId AND m.ItemVariantId = k.ItemVariantId AND m.CompanyId = @CompanyId AND m.QtyBase < 0
           AND m.ReversalOfId IS NULL AND m.MovementDate <= @AtDate AND t.Code NOT IN ('COUNT_MINUS', 'LOT_CHANGE_OUT', 'CUSTODY_OUT'))
    FROM (SELECT DISTINCT WarehouseId, ItemVariantId FROM #k) AS k;

    SELECT FromDays, ToDays, DepreciationPct FROM #b ORDER BY FromDays;

    SELECT p.WarehouseId, w.Code AS WarehouseCode, w.Name AS WarehouseName, w.DimensionValueId AS WarehouseDimensionId, p.ItemVariantId, v.Code AS VariantCode,
        v.Name AS VariantName, u.Code AS BaseUomCode, NULLIF(p.LotKey, 0) AS LotId, lot.LotCode, MIN(k.Method) AS ValuationMethod, SUM(p.Qty) AS Qty,
        SUM(p.Value) AS Value, MIN(CASE WHEN p.Qty > 0 THEN p.PieceDate END) AS OldestDate, o.LastIssueDate,
        CAST(CASE WHEN ISNULL(o.LastIssueDate, MIN(CASE WHEN p.Qty > 0 THEN p.PieceDate END)) <= DATEADD(DAY, -@Days, @AtDate) THEN 1 ELSE 0 END AS bit)
            AS IsNoMovement
    FROM #p AS p
    JOIN (SELECT WarehouseId, ItemVariantId, LotKey, MIN(Method) AS Method FROM #k GROUP BY WarehouseId, ItemVariantId, LotKey) AS k
        ON k.WarehouseId = p.WarehouseId AND k.ItemVariantId = p.ItemVariantId AND k.LotKey = p.LotKey
    JOIN inv.Warehouse AS w ON w.Id = p.WarehouseId
    JOIN core.ItemVariant AS v ON v.Id = p.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    LEFT JOIN inv.Lot AS lot ON lot.Id = NULLIF(p.LotKey, 0)
    LEFT JOIN #o AS o ON o.WarehouseId = p.WarehouseId AND o.ItemVariantId = p.ItemVariantId
    GROUP BY p.WarehouseId, w.Code, w.Name, w.DimensionValueId, p.ItemVariantId, v.Code, v.Name, u.Code, p.LotKey, lot.LotCode, o.LastIssueDate
    ORDER BY w.Code, v.Code, lot.LotCode;

    SELECT p.WarehouseId, p.ItemVariantId, NULLIF(p.LotKey, 0) AS LotId, b.FromDays, SUM(p.Qty) AS Qty, SUM(p.Value) AS Value
    FROM #p AS p
    CROSS APPLY (SELECT TOP (1) FromDays FROM #b WHERE FromDays <= CASE WHEN p.PieceDate > @AtDate THEN 0 ELSE DATEDIFF(DAY, p.PieceDate, @AtDate) END ORDER BY FromDays DESC) AS b
    GROUP BY p.WarehouseId, p.ItemVariantId, p.LotKey, b.FromDays;
END;
