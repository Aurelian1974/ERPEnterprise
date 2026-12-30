CREATE OR ALTER PROCEDURE purch.usp_SupplierReturn_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Returul la furnizor (02.04, A4 3.5): antetul, cu returul pe care il storneaza si cu stornarea lui (R216), si liniile, cu NIR-ul sursa al fiecarei linii; linia
    -- stornarii il arata pe al liniei originale, cu acelasi numar. Doar din firma data.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.Number, r.TransactionTypeId, t.Code AS TransactionCode, t.Mode AS TransactionMode, r.PartnerId, p.Name AS PartnerName, r.DepotId, r.WarehouseId, r.ReturnDate,
           r.CurrencyCode, r.ExchangeRate, r.ReasonId, r.Reason, r.ExpectCreditNote, r.TransportUit, r.VehicleNo, r.DriverName, r.[Status], r.NetAmount, r.NetAmountRon,
           r.VatAmountRon, r.CostAmountRon, r.ValidatedAt, r.ValidatedBy, r.Notes, r.CreatedBy, r.ReversalOfId, o.Number AS ReversalOfNumber, x.Id AS ReversedById,
           x.Number AS ReversedByNumber, r.RowVersion
    FROM purch.SupplierReturn AS r
    JOIN core.TransactionType AS t ON t.Id = r.TransactionTypeId
    JOIN core.Partner AS p ON p.Id = r.PartnerId
    LEFT JOIN purch.SupplierReturn AS o ON o.Id = r.ReversalOfId
    LEFT JOIN purch.SupplierReturn AS x ON x.ReversalOfId = r.Id
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.UomId, u.Code AS UomCode, l.UomFactor, l.Qty, l.QtyBase, l.LotId, l.LotCode,
           l.SerialId, l.SerialNo, l.SourceReceiptLineId, l.SourceTrackingId, gr.Id AS SourceReceiptId, gr.Number AS SourceReceiptNumber, l.UnitPrice, l.DiscountPct, l.VatRateId,
           vr.[Percent] AS VatPercent, l.NetAmount, l.NetAmountRon, l.VatAmountRon, l.UnitCostRon, l.CostAmountRon, l.CostCenterId, l.ProjectId, l.StockMovementId,
           l.InvoicedQtyBase
    FROM purch.SupplierReturnLine AS l
    JOIN purch.SupplierReturn AS r ON r.Id = l.ReturnId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    JOIN core.VatRate AS vr ON vr.Id = l.VatRateId
    LEFT JOIN purch.SupplierReturnLine AS ol ON ol.ReturnId = r.ReversalOfId AND ol.LineNumber = l.LineNumber
    LEFT JOIN purch.GoodsReceiptLine AS rl ON rl.Id = ISNULL(l.SourceReceiptLineId, ol.SourceReceiptLineId)
    LEFT JOIN purch.GoodsReceipt AS gr ON gr.Id = rl.ReceiptId
    WHERE l.ReturnId = @Id AND r.CompanyId = @CompanyId
    ORDER BY l.LineNumber;
END;
