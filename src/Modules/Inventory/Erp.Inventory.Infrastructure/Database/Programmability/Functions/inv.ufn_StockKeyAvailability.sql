CREATE OR ALTER FUNCTION inv.ufn_StockKeyAvailability (@WarehouseId int, @DepotKey int, @ItemVariantId int, @MinExpiryDate date)
RETURNS TABLE
AS
RETURN
    -- Disponibilul curent al unei chei (02.05, S5 3.1): in stoc; nedisponibil (loturile cu alta stare decat Disponibil, lotul tehnic, tot stocul
    -- unei gestiuni sau al unui depozit blocat, inactiv, de tranzit, de custodie, de retur sau SGR); rezervatul specific (pe randurile utilizabile)
    -- si cel generic; disponibilul = in stoc − nedisponibil − rezervat. EligibleFree = liberul (in stoc − rezervat specific) doar pe loturile cu
    -- termenul cel putin @MinExpiryDate (durata minima ceruta de client, S5 regula 4), inaintea rezervatului generic.
    WITH Place AS (
        SELECT CASE WHEN w.IsActive = 1 AND w.IsBlocked = 0 AND ISNULL(d.IsBlocked, 0) = 0 AND w.Kind NOT IN (3, 4) AND w.Purpose = 1 THEN 1 ELSE 0 END AS Ok
        FROM inv.Warehouse AS w
        LEFT JOIN inv.Depot AS d ON d.Id = NULLIF(@DepotKey, 0)
        WHERE w.Id = @WarehouseId
    ),
    Keyed AS (
        SELECT s.QtyOnHand, s.ReservedQty,
            CASE WHEN p.Ok = 1 AND (s.LotId IS NULL OR (l.Status = 1 AND l.IsTechnical = 0)) THEN 1 ELSE 0 END AS IsUsable,
            CASE WHEN @MinExpiryDate IS NULL OR l.ExpiryDate IS NULL OR l.ExpiryDate >= @MinExpiryDate THEN 1 ELSE 0 END AS IsEligible
        FROM inv.Stock AS s
        CROSS JOIN Place AS p
        LEFT JOIN inv.Lot AS l ON l.Id = s.LotId
        WHERE s.WarehouseId = @WarehouseId AND s.DepotKey = @DepotKey AND s.ItemVariantId = @ItemVariantId
    ),
    Totals AS (
        SELECT CAST(ISNULL(SUM(k.QtyOnHand), 0) AS decimal(19,6)) AS OnHand,
            CAST(ISNULL(SUM(CASE WHEN k.IsUsable = 0 AND k.QtyOnHand > 0 THEN k.QtyOnHand ELSE 0 END), 0) AS decimal(19,6)) AS Unavailable,
            CAST(ISNULL(SUM(CASE WHEN k.IsUsable = 1 THEN k.ReservedQty ELSE 0 END), 0) AS decimal(19,6)) AS SpecificReserved,
            CAST(ISNULL(SUM(CASE WHEN k.IsUsable = 1 AND k.IsEligible = 1 THEN k.QtyOnHand - k.ReservedQty ELSE 0 END), 0) AS decimal(19,6)) AS EligibleFree
        FROM Keyed AS k
    )
    SELECT t.OnHand, t.Unavailable, t.SpecificReserved, CAST(ISNULL(b.GenericReservedQty, 0) AS decimal(19,6)) AS GenericReserved,
        CAST(t.OnHand - t.Unavailable - t.SpecificReserved - ISNULL(b.GenericReservedQty, 0) AS decimal(19,6)) AS Available, t.EligibleFree
    FROM Totals AS t
    LEFT JOIN inv.ReservationBalance AS b ON b.WarehouseId = @WarehouseId AND b.DepotKey = @DepotKey AND b.ItemVariantId = @ItemVariantId;
