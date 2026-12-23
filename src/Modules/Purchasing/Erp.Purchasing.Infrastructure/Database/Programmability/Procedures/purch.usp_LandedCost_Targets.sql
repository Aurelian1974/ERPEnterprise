CREATE OR ALTER PROCEDURE purch.usp_LandedCost_Targets
    @CompanyId  int,
    @ReceiptIds core.BigIdList READONLY
AS
BEGIN
    -- Tintele unui CA-NIR (02.04 A6 4.5): liniile stocabile receptionate ale NIR-urilor alese, cu valoarea la cost, greutatea si volumul articolului, si randurile
    -- lor de urmarire (tinta corectiei in Stocuri). IsReversed = NIR-ul are un NIR de stornare. @ReceiptIds = NIR-urile alese (core.BigIdList), doar ale firmei.
    -- Cifrele (SP-29): GoodsReceipt.Status 3 Validat (NIR-ul de stornare validat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id AS ReceiptId, l.Id AS ReceiptLineId, r.[Status] AS ReceiptStatus,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM purch.GoodsReceipt AS x WHERE x.ReversalOfId = r.Id AND x.[Status] = 3) OR r.ReversalOfId IS NOT NULL THEN 1 ELSE 0 END AS bit)
               AS IsReversed,
           l.ItemVariantId, l.AcceptedQtyBase, CONVERT(decimal(19,4), l.UnitCostRon * l.AcceptedQtyBase) AS NetAmountRon,
           COALESCE(it.GrossWeightKg, it.NetWeightKg) AS WeightKg, it.VolumeM3
    FROM @ReceiptIds AS x
    JOIN purch.GoodsReceipt AS r ON r.Id = x.Id AND r.CompanyId = @CompanyId
    JOIN purch.GoodsReceiptLine AS l ON l.ReceiptId = r.Id AND l.AcceptedQtyBase > 0
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId AND it.IsStockable = 1
    ORDER BY r.Id, l.LineNumber;

    SELECT t.LineId, t.Id AS TrackingId
    FROM purch.GoodsReceiptLineTracking AS t
    JOIN purch.GoodsReceiptLine AS l ON l.Id = t.LineId
    JOIN @ReceiptIds AS x ON x.Id = l.ReceiptId
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId AND r.CompanyId = @CompanyId
    ORDER BY t.LineId, t.Seq;
END;
