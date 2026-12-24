CREATE OR ALTER FUNCTION inv.ufn_InventoryCountKeys (@InventoryCountId bigint)
RETURNS TABLE
AS
RETURN
    -- Cheile de numarare ale unui inventar (02.05, S6 regula 3, 3.3, 3.4): cheile din instantaneu si cele gasite la numarare (loturi noi, articole
    -- in plus, serii), cu scripticul, costul unitar, totalurile rundelor 1–3 si starea renumararii:
    --   runda 2 e ceruta cand diferenta rundei 1 fata de scriptic depaseste CountRecountPct (doar cu scriptic pozitiv) sau CountRecountValue,
    --   ori cand comisia a cerut-o; runda 3, cand runda 2 difera de prima sau la cererea comisiei;
    --   cantitatea finala: runda 3, altfel runda 2 egala cu prima, altfel runda 1 cand nu e ceruta renumararea; NULL = numarare neterminata.
    -- Cifrele (SP-29), Round: 1–3 runda de numarare. Soldul se cauta cu firma in filtru, pe IX_Stock_ItemVariantId (CompanyId, ItemVariantId) (SQL-16c, R151).
    WITH Book AS (
        SELECT s.ItemVariantId, s.LotId, s.SerialId, s.BinCode, s.LotKey, s.SerialKey, s.BinKey, N'|' AS NewLotKey, CAST(NULL AS nvarchar(40)) AS NewLotCode,
            CAST(NULL AS date) AS NewExpiryDate, s.BookQty, s.UnitCost, s.InventoryListId
        FROM inv.InventorySnapshot AS s
        WHERE s.InventoryCountId = @InventoryCountId
    ),
    Counted AS (
        SELECT l.ItemVariantId, l.LotKey, l.SerialKey, l.BinKey, l.NewLotKey, MIN(l.InventoryListId) AS InventoryListId,
            MAX(l.LotId) AS LotId, MAX(l.SerialId) AS SerialId, MAX(l.BinCode) AS BinCode, MAX(l.NewLotCode) AS NewLotCode, MAX(l.NewExpiryDate) AS NewExpiryDate,
            SUM(CASE WHEN l.Round = 1 THEN l.QtyBase END) AS R1, SUM(CASE WHEN l.Round = 2 THEN l.QtyBase END) AS R2,
            SUM(CASE WHEN l.Round = 3 THEN l.QtyBase END) AS R3,
            MAX(CAST(l.IsForeignSerial AS int)) AS IsForeignSerial, MAX(l.ForeignWarehouseId) AS ForeignWarehouseId, MAX(l.CountedAt) AS LastCountedAt
        FROM inv.InventoryCountLine AS l
        WHERE l.InventoryCountId = @InventoryCountId
        GROUP BY l.ItemVariantId, l.LotKey, l.SerialKey, l.BinKey, l.NewLotKey
    ),
    Keys AS (
        SELECT COALESCE(b.ItemVariantId, c.ItemVariantId) AS ItemVariantId, COALESCE(b.LotId, c.LotId) AS LotId, COALESCE(b.SerialId, c.SerialId) AS SerialId,
            COALESCE(b.BinCode, c.BinCode) AS BinCode, COALESCE(b.NewLotCode, c.NewLotCode) AS NewLotCode,
            COALESCE(b.NewExpiryDate, c.NewExpiryDate) AS NewExpiryDate, COALESCE(b.NewLotKey, c.NewLotKey) AS NewLotKey,
            COALESCE(b.LotKey, c.LotKey) AS LotKey, COALESCE(b.SerialKey, c.SerialKey) AS SerialKey, COALESCE(b.BinKey, c.BinKey) AS BinKey,
            COALESCE(b.InventoryListId, c.InventoryListId) AS InventoryListId,
            CASE WHEN b.ItemVariantId IS NULL THEN 0 ELSE 1 END AS InSnapshot, ISNULL(b.BookQty, 0) AS BookQty, b.UnitCost AS SnapshotUnitCost,
            c.R1, c.R2, c.R3, ISNULL(c.IsForeignSerial, 0) AS IsForeignSerial, c.ForeignWarehouseId, c.LastCountedAt
        FROM Book AS b
        FULL JOIN Counted AS c ON c.ItemVariantId = b.ItemVariantId AND c.LotKey = b.LotKey AND c.SerialKey = b.SerialKey AND c.BinKey = b.BinKey
            AND c.NewLotKey = b.NewLotKey
    ),
    Costed AS (
        SELECT k.*, COALESCE(k.SnapshotUnitCost,
                (SELECT TOP (1) s.LastUnitCost FROM inv.Stock AS s WHERE s.CompanyId = ic.CompanyId AND s.WarehouseId = ic.WarehouseId AND s.ItemVariantId = k.ItemVariantId
                 AND s.LastUnitCost IS NOT NULL ORDER BY s.LastMovementAt DESC), 0) AS UnitCost,
            CAST(ISNULL(ss.CountRecountPct, 2) AS decimal(9,4)) AS Pct, ISNULL(ss.CountRecountValue, 500) AS Threshold,
            CASE WHEN EXISTS (SELECT 1 FROM inv.InventoryRecountRequest AS q WHERE q.InventoryCountId = @InventoryCountId AND q.ItemVariantId = k.ItemVariantId
                              AND q.LotKey = k.LotKey AND q.SerialKey = k.SerialKey AND q.BinKey = k.BinKey AND q.Round = 2) THEN 1 ELSE 0 END AS Requested2,
            CASE WHEN EXISTS (SELECT 1 FROM inv.InventoryRecountRequest AS q WHERE q.InventoryCountId = @InventoryCountId AND q.ItemVariantId = k.ItemVariantId
                              AND q.LotKey = k.LotKey AND q.SerialKey = k.SerialKey AND q.BinKey = k.BinKey AND q.Round = 3) THEN 1 ELSE 0 END AS Requested3
        FROM Keys AS k
        JOIN inv.InventoryCount AS ic ON ic.Id = @InventoryCountId
        LEFT JOIN inv.StockSettings AS ss ON ss.CompanyId = ic.CompanyId
    ),
    Flagged AS (
        SELECT c.*,
            CASE WHEN c.R1 IS NOT NULL AND c.SerialKey = 0
                      AND (c.Requested2 = 1
                           OR (c.BookQty > 0 AND ABS(c.R1 - c.BookQty) * 100 > c.Pct * c.BookQty)
                           OR ABS(c.R1 - c.BookQty) * c.UnitCost > c.Threshold) THEN 1 ELSE 0 END AS NeedsRound2
        FROM Costed AS c
    )
    SELECT f.ItemVariantId, f.LotId, f.SerialId, f.BinCode, f.NewLotCode, f.NewExpiryDate, f.LotKey, f.SerialKey, f.BinKey, f.NewLotKey, f.InventoryListId,
        f.InSnapshot, f.BookQty, f.UnitCost, f.R1, f.R2, f.R3, f.IsForeignSerial, f.ForeignWarehouseId, f.LastCountedAt, f.NeedsRound2,
        CASE WHEN f.Requested3 = 1 OR (f.R2 IS NOT NULL AND f.R2 <> ISNULL(f.R1, 0)) THEN 1 ELSE 0 END AS NeedsRound3,
        CASE WHEN f.R3 IS NOT NULL THEN f.R3
             WHEN f.Requested3 = 1 OR (f.R2 IS NOT NULL AND f.R2 <> ISNULL(f.R1, 0)) THEN NULL
             WHEN f.R2 IS NOT NULL THEN f.R2
             WHEN f.NeedsRound2 = 1 THEN NULL
             ELSE f.R1 END AS FinalQty
    FROM Flagged AS f;
