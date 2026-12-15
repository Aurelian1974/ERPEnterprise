CREATE OR ALTER PROCEDURE inv.usp_Stock_Availability
    @CompanyId   int,
    @DepotId     int = NULL,
    @WarehouseId int = NULL,
    @Variants    inv.IdList READONLY,
    @OnDate      date
AS
BEGIN
    -- Disponibilul unui set de variante (02.05, S2 6, S5 3.1; IStockLedger.GetAvailabilityAsync), pe gestiune si depozit: stocul la data ceruta
    -- (soldurile pe zile); nedisponibilul din acel stoc (loturile cu alta stare decat Disponibil, lotul tehnic, gestiunea sau depozitul blocat,
    -- tranzitul, custodia, gestiunile de retur si SGR, ca in inv.ufn_StockKeyAvailability); rezervatul ferm, cererile in asteptare si marfa in
    -- tranzit spre gestiune, curente. Disponibilul = in stoc − nedisponibil − rezervat, fara sa coboare sub zero din rezervari (S5-A1).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Balances AS (
        SELECT b.ItemVariantId, b.WarehouseId, b.DepotKey,
            SUM(b.QtyIn - b.QtyOut) AS OnHand,
            SUM(CASE WHEN w.IsBlocked = 1 OR ISNULL(d.IsBlocked, 0) = 1 OR w.IsActive = 0 OR w.Kind IN (3, 4) OR w.Purpose <> 1
                          OR (b.LotKey <> 0 AND (l.Status <> 1 OR l.IsTechnical = 1)) THEN b.QtyIn - b.QtyOut ELSE 0 END) AS UnusableQty
        FROM inv.StockDayBalance AS b
        JOIN inv.Warehouse AS w ON w.Id = b.WarehouseId
        LEFT JOIN inv.Depot AS d ON d.Id = NULLIF(b.DepotKey, 0)
        LEFT JOIN inv.Lot AS l ON l.Id = NULLIF(b.LotKey, 0)
        WHERE w.CompanyId = @CompanyId AND b.BalanceDate <= @OnDate AND b.ItemVariantId IN (SELECT Id FROM @Variants)
          AND (@WarehouseId IS NULL OR b.WarehouseId = @WarehouseId) AND (@DepotId IS NULL OR b.DepotKey = @DepotId)
        GROUP BY b.ItemVariantId, b.WarehouseId, b.DepotKey, b.LotKey
    ),
    Stock AS (
        SELECT ItemVariantId, WarehouseId, DepotKey, SUM(OnHand) AS OnHand, SUM(CASE WHEN UnusableQty > 0 THEN UnusableQty ELSE 0 END) AS Unavailable
        FROM Balances
        GROUP BY ItemVariantId, WarehouseId, DepotKey
    ),
    Reserved AS (
        SELECT r.ItemVariantId, r.WarehouseId, r.DepotKey, SUM(r.QtyReserved - r.QtyConsumed - r.QtyReleased) AS Reserved, SUM(r.QtyWaiting) AS Waiting
        FROM inv.Reservation AS r
        WHERE r.CompanyId = @CompanyId AND r.Kind = 1 AND r.Status IN (1, 2, 3, 7) AND r.ItemVariantId IN (SELECT Id FROM @Variants)
          AND (@WarehouseId IS NULL OR r.WarehouseId = @WarehouseId) AND (@DepotId IS NULL OR r.DepotKey = @DepotId)
        GROUP BY r.ItemVariantId, r.WarehouseId, r.DepotKey
    ),
    Transit AS (
        SELECT np.ItemVariantId, s.ToWarehouseId AS WarehouseId, ISNULL(s.ToDepotId, 0) AS DepotKey,
            SUM(np.QtyBase - ISNULL(x.Consumed, 0)) AS InTransitIn
        FROM inv.TransitShipment AS s
        JOIN inv.StockDocumentLine AS np ON np.DocumentId = s.NpDocumentId
        OUTER APPLY (SELECT SUM(nr.ReceivedQtyBase + CASE WHEN nr.DifferenceResolution IN (2, 3, 4, 5) THEN nr.DifferenceQtyBase ELSE 0 END) AS Consumed
                     FROM inv.StockDocumentLine AS nr JOIN inv.StockDocument AS rd ON rd.Id = nr.DocumentId
                     WHERE nr.ShipmentLineId = np.Id AND rd.Status = 2 AND rd.IsReversal = 0) AS x
        WHERE s.CompanyId = @CompanyId AND s.Status IN (1, 2) AND np.ItemVariantId IN (SELECT Id FROM @Variants)
          AND (@WarehouseId IS NULL OR s.ToWarehouseId = @WarehouseId) AND (@DepotId IS NULL OR ISNULL(s.ToDepotId, 0) = @DepotId)
        GROUP BY np.ItemVariantId, s.ToWarehouseId, ISNULL(s.ToDepotId, 0)
    ),
    Keys AS (
        SELECT ItemVariantId, WarehouseId, DepotKey FROM Stock
        UNION SELECT ItemVariantId, WarehouseId, DepotKey FROM Reserved
        UNION SELECT ItemVariantId, WarehouseId, DepotKey FROM Transit WHERE InTransitIn > 0
    )
    SELECT k.ItemVariantId, k.WarehouseId, NULLIF(k.DepotKey, 0) AS DepotId, CAST(ISNULL(s.OnHand, 0) AS decimal(19,6)) AS OnHand,
        CAST(ISNULL(r.Reserved, 0) AS decimal(19,6)) AS Reserved,
        CAST(CASE WHEN ISNULL(s.OnHand, 0) - ISNULL(s.Unavailable, 0) < 0 THEN ISNULL(s.OnHand, 0) - ISNULL(s.Unavailable, 0)
                  WHEN ISNULL(s.OnHand, 0) - ISNULL(s.Unavailable, 0) - ISNULL(r.Reserved, 0) < 0 THEN 0
                  ELSE ISNULL(s.OnHand, 0) - ISNULL(s.Unavailable, 0) - ISNULL(r.Reserved, 0) END AS decimal(19,6)) AS Available,
        CAST(ISNULL(s.Unavailable, 0) AS decimal(19,6)) AS Unavailable, CAST(ISNULL(r.Waiting, 0) AS decimal(19,6)) AS Waiting,
        CAST(CASE WHEN t.InTransitIn > 0 THEN t.InTransitIn ELSE 0 END AS decimal(19,6)) AS InTransitIn
    FROM Keys AS k
    LEFT JOIN Stock AS s ON s.ItemVariantId = k.ItemVariantId AND s.WarehouseId = k.WarehouseId AND s.DepotKey = k.DepotKey
    LEFT JOIN Reserved AS r ON r.ItemVariantId = k.ItemVariantId AND r.WarehouseId = k.WarehouseId AND r.DepotKey = k.DepotKey
    LEFT JOIN Transit AS t ON t.ItemVariantId = k.ItemVariantId AND t.WarehouseId = k.WarehouseId AND t.DepotKey = k.DepotKey
    WHERE ISNULL(s.OnHand, 0) <> 0 OR ISNULL(r.Reserved, 0) <> 0 OR ISNULL(r.Waiting, 0) <> 0 OR ISNULL(t.InTransitIn, 0) > 0
    ORDER BY k.ItemVariantId, k.WarehouseId, k.DepotKey;
END;
