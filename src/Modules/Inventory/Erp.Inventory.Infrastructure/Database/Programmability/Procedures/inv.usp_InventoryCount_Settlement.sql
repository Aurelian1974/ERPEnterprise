CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_Settlement
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Stabilirea diferentelor unui inventar (02.05, S6 3.5–3.7; machetele s6-03, s6-04): totalurile pe moduri (la cost), pragul de aprobare,
    -- perisabilitatea pe articol (norma, baza, admis, aplicat), perechile minus ↔ plus si imputarile pe persoane, la valoarea de inlocuire
    -- (diferentele) sau la diferenta de valoare (compensarile), cu TVA din cota articolului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Cantitate x cost sau pret: operanzii adusi la decimal(19,6) si decimal(18,6), ca produsul (12 zecimale) sa nu fie scurtat inaintea functiei, care il primeste la 10.

    IF NOT EXISTS (SELECT 1 FROM inv.InventoryCount WHERE Id = @Id AND CompanyId = @CompanyId)
        RETURN;

    DECLARE @Threshold decimal(19,2) = (SELECT CountApprovalThreshold FROM inv.StockSettings WHERE CompanyId = @CompanyId);

    WITH d AS (
        SELECT DiffValue, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(ShrinkageQty AS decimal(19,6)) * CAST(UnitCost AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd) AS Shrinkage, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(CASE WHEN DiffQty < 0 THEN CompensatedQty ELSE 0 END AS decimal(19,6)) * CAST(UnitCost AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd) AS Compensated,
            (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(CASE WHEN DiffQty < 0 THEN LotCorrectionQty ELSE 0 END AS decimal(19,6)) * CAST(UnitCost AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd) AS LotCorrection, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(ChargeableQty AS decimal(19,6)) * CAST(UnitCost AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd) AS Chargeable,
            (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(NonChargeableQty AS decimal(19,6)) * CAST(UnitCost AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd) AS NonChargeable,
            CASE WHEN DiffQty < 0 THEN (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST((-DiffQty - SettledQty) AS decimal(19,6)) * CAST(UnitCost AS decimal(18,6)), @AmountDecimals, @RoundingMode) AS rnd) ELSE 0 END AS Unsettled,
            CASE WHEN DiffQty < 0 AND SettledQty <> -DiffQty THEN 1 ELSE 0 END AS IsUnsettled
        FROM inv.InventoryDifference WHERE InventoryCountId = @Id AND IsForeignSerial = 0
    )
    SELECT c.Id, c.Status, c.RowVersion, c.SettledAt, c.ApprovedAt,
        ISNULL(SUM(CASE WHEN d.DiffValue > 0 THEN d.DiffValue END), 0) AS PlusValue,
        ISNULL(-SUM(CASE WHEN d.DiffValue < 0 THEN d.DiffValue END), 0) AS MinusValue,
        ISNULL(-SUM(d.DiffValue), 0) AS NetMinusValue,
        ISNULL(SUM(d.Shrinkage), 0) AS ShrinkageValue, ISNULL(SUM(d.Compensated), 0) AS CompensatedValue,
        ISNULL(SUM(d.LotCorrection), 0) AS LotCorrectionValue, ISNULL(SUM(d.Chargeable), 0) AS ChargeableValue,
        ISNULL(SUM(d.NonChargeable), 0) AS NonChargeableValue, ISNULL(SUM(d.Unsettled), 0) AS UnsettledValue,
        ISNULL(SUM(d.IsUnsettled), 0) AS UnsettledLines, @Threshold AS ApprovalThreshold,
        CAST(CASE WHEN @Threshold IS NOT NULL AND ISNULL(-SUM(d.DiffValue), 0) > @Threshold THEN 1 ELSE 0 END AS bit) AS NeedsApproval
    FROM inv.InventoryCount AS c
    LEFT JOIN d ON 1 = 1
    WHERE c.Id = @Id
    GROUP BY c.Id, c.Status, c.RowVersion, c.SettledAt, c.ApprovedAt;

    SELECT f.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, f.ShrinkageNormId, f.[Percent], f.Base, f.LegalReference, f.FromDate,
        f.BaseQty, f.AdmittedQty, f.MinusQty, f.ShrinkageQty
    FROM inv.ufn_InventoryShrinkage(@Id) AS f
    JOIN core.ItemVariant AS v ON v.Id = f.ItemVariantId
    WHERE f.MinusQty > 0 OR f.ShrinkageQty > 0
    ORDER BY v.Code;

    SELECT x.Id, x.Kind, x.MinusDifferenceId, mv.Code AS MinusVariantCode, ml.LotCode AS MinusLotCode, x.PlusDifferenceId, pv.Code AS PlusVariantCode,
        ISNULL(pl.LotCode, p.NewLotCode) AS PlusLotCode, g.Code AS ConfusableGroupCode, x.Qty, x.MinusUnitCost, x.PlusUnitCost, x.ValueDiff, x.IsProposed
    FROM inv.InventoryCompensation AS x
    JOIN inv.InventoryDifference AS m ON m.Id = x.MinusDifferenceId
    JOIN inv.InventoryDifference AS p ON p.Id = x.PlusDifferenceId
    JOIN core.ItemVariant AS mv ON mv.Id = m.ItemVariantId
    JOIN core.ItemVariant AS pv ON pv.Id = p.ItemVariantId
    LEFT JOIN inv.Lot AS ml ON ml.Id = m.LotId
    LEFT JOIN inv.Lot AS pl ON pl.Id = p.LotId
    LEFT JOIN inv.ConfusableGroup AS g ON g.Id = x.ConfusableGroupId
    WHERE x.InventoryCountId = @Id
    ORDER BY x.Kind, x.Id;

    WITH i AS (
        SELECT i.Id, i.InventoryDifferenceId, i.InventoryCompensationId, i.EmployeeId, i.PartnerId, i.SharePct,
            (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(
                CASE WHEN i.InventoryDifferenceId IS NOT NULL THEN d.ChargeableQty * ISNULL(d.ReplacementPrice, d.UnitCost)
                     ELSE x.ValueDiff END * i.SharePct / 100, @AmountDecimals, @RoundingMode) AS rnd) AS Amount,
            ISNULL(vr.[Percent], 0) AS VatPercent
        FROM inv.InventoryImputation AS i
        LEFT JOIN inv.InventoryDifference AS d ON d.Id = i.InventoryDifferenceId
        LEFT JOIN inv.InventoryCompensation AS x ON x.Id = i.InventoryCompensationId
        LEFT JOIN inv.InventoryDifference AS xm ON xm.Id = x.MinusDifferenceId
        JOIN core.ItemVariant AS v ON v.Id = ISNULL(d.ItemVariantId, xm.ItemVariantId)
        JOIN core.Item AS it ON it.Id = v.ItemId
        LEFT JOIN core.VatRate AS vr ON vr.Id = it.DefaultVatRateId
        WHERE i.InventoryCountId = @Id
    )
    SELECT i.Id, i.InventoryDifferenceId, i.InventoryCompensationId, i.EmployeeId, i.PartnerId,
        CASE WHEN e.Id IS NOT NULL THEN CONCAT(e.FirstName, N' ', e.LastName) ELSE p.Name END AS PersonName, i.SharePct, i.Amount, i.VatPercent,
        CAST((SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(i.Amount * i.VatPercent / 100, @AmountDecimals, @RoundingMode) AS rnd) AS decimal(19,2)) AS VatAmount
    FROM i
    LEFT JOIN core.Employee AS e ON e.Id = i.EmployeeId
    LEFT JOIN core.Partner AS p ON p.Id = i.PartnerId
    ORDER BY PersonName, i.Id;
END;
