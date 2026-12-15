CREATE OR ALTER PROCEDURE inv.usp_Item_MergeCheck
    @ItemId int
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Unificarea articolului eliminat (02.01, 5, decizia D6; N5.3): gestiunile, din toate firmele, in care oricare varianta a lui are stoc,
    -- cantitate rezervata sau rezervari deschise (active, in asteptare, partial livrate, neacoperite). Stocul nu se muta automat: se
    -- goleste intai prin transfer sau inventar.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH used AS (
        SELECT s.WarehouseId
        FROM inv.Stock AS s
        JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId
        WHERE v.ItemId = @ItemId AND (s.QtyOnHand <> 0 OR s.ReservedQty <> 0)
        UNION
        SELECT r.WarehouseId
        FROM inv.Reservation AS r
        JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
        WHERE v.ItemId = @ItemId AND r.Status IN (1, 2, 3, 7))
    SELECT w.Code, w.Name
    FROM used AS u
    JOIN inv.Warehouse AS w ON w.Id = u.WarehouseId
    ORDER BY w.Code, w.Id;
END;
