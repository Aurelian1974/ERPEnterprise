CREATE OR ALTER PROCEDURE inv.usp_InventoryDifference_SyncPairs
    @InventoryCountId bigint,
    @UserId           int
AS
BEGIN
    -- Intern (02.05, S6 3.6): cantitatile compensate si corectiile de lot ale diferentelor, din perechile minus ↔ plus ale inventarului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE d
    SET CompensatedQty = ISNULL(p.Compensated, 0), LotCorrectionQty = ISNULL(p.LotCorrection, 0), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM inv.InventoryDifference AS d
    OUTER APPLY (
        SELECT SUM(CASE WHEN x.Kind = 1 THEN x.Qty END) AS Compensated, SUM(CASE WHEN x.Kind = 2 THEN x.Qty END) AS LotCorrection
        FROM inv.InventoryCompensation AS x
        WHERE x.InventoryCountId = @InventoryCountId AND (x.MinusDifferenceId = d.Id OR x.PlusDifferenceId = d.Id)
    ) AS p
    WHERE d.InventoryCountId = @InventoryCountId
      AND (d.CompensatedQty <> ISNULL(p.Compensated, 0) OR d.LotCorrectionQty <> ISNULL(p.LotCorrection, 0));
END;
