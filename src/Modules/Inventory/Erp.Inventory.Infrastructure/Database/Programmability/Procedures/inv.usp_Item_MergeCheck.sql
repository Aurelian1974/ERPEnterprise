CREATE OR ALTER PROCEDURE inv.usp_Item_MergeCheck
    @ItemId int
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Unificarea articolului eliminat (02.01, 5, decizia D6; N5.3): gestiunile, din toate firmele, in care oricare varianta a lui are stoc,
    -- cantitate rezervata sau rezervari deschise (active, in asteptare, partial livrate, neacoperite). Stocul nu se muta automat: se
    -- goleste intai prin transfer sau inventar.
    -- Cifrele (SP-29), Status la rezervare: 1 activa, 2 in asteptare, 3 partial livrata, 7 neacoperita.
    -- Filtrul pe firme (core.Company) lasa cautarea pe index: stocul pe IX_Stock_ItemVariantId (CompanyId, ItemVariantId) (SQL-16c, migrarea
    -- 2026.12.287), rezervarile pe IX_Reservation_Company_Status (CompanyId, Status), cu varianta inclusa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH used AS (
        SELECT s.WarehouseId
        FROM inv.Stock AS s
        JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId
        WHERE s.CompanyId IN (SELECT Id FROM core.Company) AND v.ItemId = @ItemId AND (s.QtyOnHand <> 0 OR s.ReservedQty <> 0)
        UNION
        SELECT r.WarehouseId
        FROM inv.Reservation AS r
        JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
        WHERE r.CompanyId IN (SELECT Id FROM core.Company) AND v.ItemId = @ItemId AND r.Status IN (1, 2, 3, 7))
    SELECT w.Code, w.Name
    FROM used AS u
    JOIN inv.Warehouse AS w ON w.Id = u.WarehouseId
    ORDER BY w.Code, w.Id;
END;
