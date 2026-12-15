CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- NIR-ul cu liniile, randurile de urmarire si sursele (02.04, A4 3.2–3.3). Seturi: antet, linii (cu cota de TVA si cat s-a facturat din cantitatea acceptata),
    -- urmarire, surse (liniile sursa ale fiecarei linii, cu numarul documentului sursa).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.Number, r.TransactionTypeId, t.Code AS TransactionCode, t.Mode AS TransactionMode, t.Behavior, r.PartnerId, p.Name AS PartnerName, r.DepotId, r.WarehouseId,
           r.ReceiptDate, r.AccountingDate, r.CurrencyCode, r.ExchangeRate, r.ExchangeRateDate, r.SupplierDocKind, r.SupplierDocNo, r.SupplierDocDate, r.[Status], r.IsReversal,
           r.ReversalOfId, r.ReversedById, r.NetAmount, r.NetAmountRon, r.VatAmountRon, r.ValidatedAt, r.ValidatedBy, r.Notes, r.CreatedBy, r.RowVersion, r.IsBlind, r.CountingClosedAt, r.RecountUsed
    FROM purch.GoodsReceipt AS r
    JOIN core.Partner AS p ON p.Id = r.PartnerId
    JOIN core.TransactionType AS t ON t.Id = r.TransactionTypeId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.ItemVariantId, v.Code AS VariantCode, CASE WHEN it.Name = v.Name THEN v.Name ELSE it.Name + N' · ' + v.Name END AS VariantName, l.UomId, u.Code AS UomCode, l.UomFactor, l.DocQty, l.ExpectedQty, l.CountedQty,
           l.AcceptedQty, l.RefusedQty, l.AcceptedQtyBase, l.UnitPrice, l.DiscountPct, l.VatRateId, vr.[Percent] AS VatPercent, l.NetAmount, l.NetAmountRon, l.VatAmountRon,
           l.UnitCostRon, l.CostCenterId, l.ProjectId, l.CloseSourceRemainder, l.OverToleranceReason, l.Notes, l.PreviousCountedQty,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv WHERE rv.ReversalOfLineId = l.Id) THEN 1 ELSE 0 END AS bit) AS IsReversed,
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = l.Id
                     AND d.ConsumptionGroup = 'INVOICE' AND d.State = 2), 0) AS InvoicedBase, it.IsStockable, l.NonStockAssetKind
    FROM purch.GoodsReceiptLine AS l
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    JOIN core.VatRate AS vr ON vr.Id = l.VatRateId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId
    ORDER BY l.LineNumber;

    SELECT t.Id, t.LineId, t.Seq, t.Qty, t.QtyBase, t.LotCode, t.ProductionDate, t.ExpiryDate, t.SerialNo, t.Gs1Raw, t.LotId, t.SerialId, t.StockMovementId
    FROM purch.GoodsReceiptLineTracking AS t
    JOIN purch.GoodsReceiptLine AS l ON l.Id = t.LineId
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId
    ORDER BY l.LineNumber, t.Seq;

    SELECT s.LineId, s.SourceDocumentType, s.SourceDocumentId, s.SourceLineId,
           CASE s.SourceDocumentType WHEN 'Purchasing.PurchaseOrder' THEN (SELECT o.Number FROM purch.PurchaseOrder AS o WHERE o.Id = s.SourceDocumentId)
                                     WHEN 'Purchasing.SupplierDeliveryNote' THEN (SELECT n.Number FROM purch.SupplierDeliveryNote AS n WHERE n.Id = s.SourceDocumentId) END AS SourceNumber
    FROM purch.GoodsReceiptLineSource AS s
    JOIN purch.GoodsReceiptLine AS l ON l.Id = s.LineId
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId
    ORDER BY l.LineNumber, s.Id;

    -- Diferentele liniilor (A4 3.4).
    SELECT d.Id, d.LineId, d.Kind, d.Qty, d.Decision, d.ReasonId, d.Notes, d.IsAuto
    FROM purch.GoodsReceiptDiscrepancy AS d
    JOIN purch.GoodsReceiptLine AS l ON l.Id = d.LineId
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId
    ORDER BY l.LineNumber, d.Kind, d.Id;
END;
