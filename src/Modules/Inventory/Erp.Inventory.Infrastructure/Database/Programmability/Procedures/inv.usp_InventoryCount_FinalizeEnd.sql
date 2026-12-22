CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_FinalizeEnd
    @CompanyId        int,
    @Id               bigint,
    @DifferenceNumber nvarchar(40) = NULL,
    @AccountingDate   date,
    @LotChangeId      int = NULL,
    @Movements        inv.tt_DifferenceMovement READONLY,
    @UserId           int
AS
BEGIN
    -- Sfarsitul finalizarii (02.05, S6 3.9 pasii 2–3), dupa inregistrarea miscarilor: leaga miscarile de diferente si pune costul real al
    -- iesirii (S3) in valoarea minusurilor, ca procesul-verbal sa bata cu nota; inventarul devine finalizat. Intoarce propunerile de depreciere.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Cantitate x cost sau pret: operanzii adusi la decimal(19,6) si decimal(18,6), ca produsul (12 zecimale) sa nu fie scurtat inaintea functiei, care il primeste la 10.
    -- Costul miscarilor (SUM, decimal(38,2)) adunat cu corectia de lot (decimal(38,6)) ar da decimal(38,2): suma ar ajunge la functie deja rotunjita la doua
    -- zecimale, cu jumatatea in sus, indiferent de modul firmei. Costul e adus la decimal(19,2), iar corectia de lot e produsul decimal(19,6) x decimal(18,6),
    -- cu 12 zecimale; suma e decimal(38,11), deci functia o primeste intreaga la cele 10 zecimale ale ei (G94).

    IF NOT EXISTS (SELECT 1 FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId AND Status = 4)
        THROW 54653, N'Se finalizează doar un inventar cu diferențele stabilite.', 1;

    UPDATE d
    SET MovementId = x.FirstMovementId,
        UnitCost = CASE WHEN d.DiffQty < 0 AND x.Qty > 0 THEN ROUND(x.Amount / x.Qty, 6) ELSE d.UnitCost END,
        DiffValue = CASE WHEN d.DiffQty < 0 AND x.Qty > 0 THEN -(SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(x.Amount AS decimal(19,2)) + CAST(d.LotCorrectionQty AS decimal(19,6)) * CAST(ROUND(x.Amount / x.Qty, 6) AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd) ELSE d.DiffValue END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM inv.InventoryDifference AS d
    JOIN (
        SELECT mv.InventoryDifferenceId, MIN(mv.MovementId) AS FirstMovementId, SUM(ABS(m.QtyBase)) AS Qty, SUM(ABS(m.CostAmount)) AS Amount
        FROM @Movements AS mv JOIN inv.StockMovement AS m ON m.Id = mv.MovementId
        GROUP BY mv.InventoryDifferenceId
    ) AS x ON x.InventoryDifferenceId = d.Id
    WHERE d.InventoryCountId = @Id;

    UPDATE inv.InventoryCount
    SET Status = 5, DifferenceNumber = @DifferenceNumber, AccountingDate = @AccountingDate, LotChangeId = @LotChangeId, FinalizedAt = SYSUTCDATETIME(),
        FinalizedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT c.Id, c.Number, c.RowVersion, c.HandoverId FROM inv.InventoryCount AS c WHERE c.Id = @Id;

    SELECT d.Id, d.ItemVariantId, v.Code AS VariantCode, d.LotId, lot.LotCode, lot.CkuCode, d.CountedQty, d.UnitCost,
        CAST((SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(d.CountedQty AS decimal(19,6)) * CAST(d.UnitCost AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd) AS decimal(19,2)) AS Value, d.DepreciationPct, d.DepreciationReason
    FROM inv.InventoryDifference AS d
    JOIN core.ItemVariant AS v ON v.Id = d.ItemVariantId
    LEFT JOIN inv.Lot AS lot ON lot.Id = d.LotId
    WHERE d.InventoryCountId = @Id AND d.IsDepreciationProposal = 1
    ORDER BY v.Code, d.Id;
END;
