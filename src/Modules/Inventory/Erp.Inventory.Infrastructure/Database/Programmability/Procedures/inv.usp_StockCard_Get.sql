CREATE OR ALTER PROCEDURE inv.usp_StockCard_Get
    @CompanyId     int,
    @WarehouseId   int,
    @ItemVariantId int,
    @From          date,
    @To            date
AS
BEGIN
    -- Fisa de magazie (02.05, S7 3.1; formularul 14-3-8; macheta s7-09): un SKU intr-o gestiune pe o perioada. Primul set: soldul initial; al
    -- doilea: fiecare miscare in ordinea registrului (data miscarii, PostingSeq) cu documentul, partenerul sau gestiunea pereche, lotul, seria,
    -- intrarea, iesirea si stocul dupa ea; ajustarile de cost ale perioadei apar dupa miscarile zilei lor, fara cantitate. Ultimul rand da soldul final.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @OpeningQty decimal(19,6), @OpeningValue decimal(19,2);
    SELECT @OpeningQty = ISNULL(SUM(Qty), 0), @OpeningValue = ISNULL(SUM(Value), 0)
    FROM inv.ufn_StockAtDate(@CompanyId, DATEADD(DAY, -1, @From))
    WHERE WarehouseId = @WarehouseId AND ItemVariantId = @ItemVariantId;

    SELECT w.Code AS WarehouseCode, w.Name AS WarehouseName, w.DimensionValueId AS WarehouseDimensionId, v.Code AS VariantCode, v.Name AS VariantName,
        u.Code AS BaseUomCode, @OpeningQty AS OpeningQty, @OpeningValue AS OpeningValue
    FROM inv.Warehouse AS w
    CROSS JOIN core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    WHERE w.Id = @WarehouseId AND w.CompanyId = @CompanyId AND v.Id = @ItemVariantId;

    WITH r AS (
        SELECT m.Id AS MovementId, CAST(NULL AS bigint) AS AdjustmentId, m.MovementDate AS RowDate, 0 AS Ord, m.PostingSeq AS Seq, t.Code AS MovementTypeCode,
            m.SourceModule, m.SourceDocumentType, m.SourceDocumentId, m.SourceDocumentNumber, p.Name AS PartnerName, cw.Code AS CounterWarehouseCode,
            lot.LotCode, ser.SerialNo, CASE WHEN m.QtyBase > 0 THEN m.QtyBase ELSE 0 END AS QtyIn, CASE WHEN m.QtyBase < 0 THEN -m.QtyBase ELSE 0 END AS QtyOut,
            m.UnitCost, m.CostAmount AS Value, m.QtyBase AS QtyDelta
        FROM inv.StockMovement AS m
        JOIN inv.MovementType AS t ON t.Id = m.MovementTypeId
        LEFT JOIN core.Partner AS p ON p.Id = m.PartnerId
        LEFT JOIN inv.StockMovement AS cm ON cm.Id = m.CounterMovementId
        LEFT JOIN inv.Warehouse AS cw ON cw.Id = cm.WarehouseId
        LEFT JOIN inv.Lot AS lot ON lot.Id = m.LotId
        LEFT JOIN inv.Serial AS ser ON ser.Id = m.SerialId
        WHERE m.CompanyId = @CompanyId AND m.WarehouseId = @WarehouseId AND m.ItemVariantId = @ItemVariantId AND m.MovementDate BETWEEN @From AND @To
        UNION ALL
        SELECT NULL, c.Id, c.AccountingDate, 1, c.Id, 'COST_ADJUSTMENT', NULL, c.SourceDocumentType, c.SourceDocumentId, NULL, NULL, NULL, lot.LotCode, NULL,
            0, 0, NULL, c.Amount, 0
        FROM inv.CostAdjustment AS c
        LEFT JOIN inv.Lot AS lot ON lot.Id = c.LotId
        WHERE c.CompanyId = @CompanyId AND c.WarehouseId = @WarehouseId AND c.ItemVariantId = @ItemVariantId AND c.InStock = 1
          AND c.AccountingDate BETWEEN @From AND @To
    )
    SELECT MovementId, AdjustmentId, RowDate, MovementTypeCode, SourceModule, SourceDocumentType, SourceDocumentId, SourceDocumentNumber, PartnerName,
        CounterWarehouseCode, LotCode, SerialNo, QtyIn, QtyOut, UnitCost, Value,
        @OpeningQty + SUM(QtyDelta) OVER (ORDER BY RowDate, Ord, Seq ROWS UNBOUNDED PRECEDING) AS BalanceQty,
        @OpeningValue + SUM(Value) OVER (ORDER BY RowDate, Ord, Seq ROWS UNBOUNDED PRECEDING) AS BalanceValue
    FROM r
    ORDER BY RowDate, Ord, Seq;
END;
