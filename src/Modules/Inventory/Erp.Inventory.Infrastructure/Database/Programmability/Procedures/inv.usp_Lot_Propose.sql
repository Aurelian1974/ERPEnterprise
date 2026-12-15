CREATE OR ALTER PROCEDURE inv.usp_Lot_Propose
    @CompanyId     int,
    @WarehouseId   int,
    @DepotId       int = NULL,
    @ItemVariantId int,
    @PartnerId     int = NULL,
    @OnDate        date,
    @ExcludeReservationsOfSourceLineId bigint = NULL
AS
BEGIN
    -- Propunerea de loturi (02.05, S4 3.5, 6; portul ProposeLotsAsync, macheta s4-03): loturile cheii cu disponibilul la data livrarii, durata
    -- minima a clientului si regula de alegere. Ordinea si excluderile le aplica apelantul (LotAllocator), ca la validare. Disponibilul lotului
    -- nu cuprinde rezervarile specifice ale altor linii (S5 regula 3); ale liniei @ExcludeReservationsOfSourceLineId raman ale ei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT @WarehouseId AS WarehouseId, @DepotId AS DepotId, @ItemVariantId AS ItemVariantId, x.Id AS LotId, x.CkuCode, x.LotCode, x.Status, x.ExpiryDate,
        x.ExpiryKind, x.FirstReceiptDate, x.IsTechnical, CAST(a.Available - ISNULL(res.Qty, 0) AS decimal(19,6)) AS Available
    FROM inv.ufn_LotAvailability(@WarehouseId, ISNULL(@DepotId, 0), @ItemVariantId, @OnDate) AS a
    JOIN inv.Lot AS x ON x.Id = a.LotId AND x.CompanyId = @CompanyId
    OUTER APPLY inv.ufn_LotReservedByOthers(@WarehouseId, ISNULL(@DepotId, 0), @ItemVariantId, x.Id, NULL, @ExcludeReservationsOfSourceLineId) AS res
    WHERE a.Available - ISNULL(res.Qty, 0) > 0;

    SELECT COALESCE(pi.MinRemainingDays, pg.MinRemainingDays, s.MinRemainingShelfLifeDays, 0) AS MinRemainingDays,
        CAST(ISNULL(ss.ExpiryPickRule, 1) AS tinyint) AS PickRule
    FROM core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN inv.ItemStockSettings AS s ON s.CompanyId = @CompanyId AND s.ItemId = i.Id
    LEFT JOIN inv.StockSettings AS ss ON ss.CompanyId = @CompanyId
    LEFT JOIN inv.PartnerShelfLifeRule AS pi ON pi.CompanyId = @CompanyId AND pi.PartnerId = @PartnerId AND pi.ItemId = i.Id
    LEFT JOIN inv.PartnerShelfLifeRule AS pg ON pg.CompanyId = @CompanyId AND pg.PartnerId = @PartnerId AND pg.ItemGroupId = i.ItemGroupId
    WHERE v.Id = @ItemVariantId;
END;
