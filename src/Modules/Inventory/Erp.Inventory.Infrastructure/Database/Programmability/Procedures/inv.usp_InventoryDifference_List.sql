CREATE OR ALTER PROCEDURE inv.usp_InventoryDifference_List
    @CompanyId        int,
    @InventoryCountId bigint,
    @NonZeroOnly      bit = 1
AS
BEGIN
    -- Diferentele inventarului dupa inchiderea numararii (02.05, S6 3.4; macheta s6-03): pe cheie, scripticul, fapticul, diferenta, costul unitar,
    -- valoarea si partile stabilite (3.5–3.7), cu seria gasita in alta gestiune marcata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, d.LotId, lot.LotCode, lot.ExpiryDate, d.NewLotCode, d.NewExpiryDate, d.SerialId,
        ser.SerialNo, d.BinCode, d.BookQty, d.CountedQty, d.DiffQty, d.UnitCost, d.DiffValue, d.IsForeignSerial, d.ShrinkageQty, d.CompensatedQty,
        d.LotCorrectionQty, d.ChargeableQty, d.NonChargeableQty, d.NonChargeableReason, ISNULL(d.ReplacementPrice, d.UnitCost) AS ReplacementPrice,
        CAST(CASE WHEN d.DiffQty < 0 AND d.IsForeignSerial = 0 THEN -d.DiffQty - d.SettledQty ELSE 0 END AS decimal(19,6)) AS UnsettledQty,
        d.IsDepreciationProposal, d.DepreciationPct, d.DepreciationReason, d.RowVersion
    FROM inv.InventoryDifference AS d
    JOIN inv.InventoryCount AS c ON c.Id = d.InventoryCountId AND c.CompanyId = @CompanyId
    JOIN core.ItemVariant AS v ON v.Id = d.ItemVariantId
    LEFT JOIN inv.Lot AS lot ON lot.Id = d.LotId
    LEFT JOIN inv.Serial AS ser ON ser.Id = d.SerialId
    WHERE d.InventoryCountId = @InventoryCountId AND (@NonZeroOnly = 0 OR d.DiffQty <> 0 OR d.IsForeignSerial = 1)
    ORDER BY v.Code, lot.ExpiryDate, ser.SerialNo, d.Id;
END;
