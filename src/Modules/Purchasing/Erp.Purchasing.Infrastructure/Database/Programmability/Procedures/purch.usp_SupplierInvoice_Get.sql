CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Factura de furnizor (02.04, A5 3.2–3.4): antetul, liniile (cu numarul documentului sursa), totalurile pe cota si scadentele; doar din firma data.
    -- CreditReason (nota de credit din factura pe linii venite din NIR, A5 4.11): 1 = facturat in plus, 2 = se refactureaza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id, i.DocKind, i.Number, i.TransactionTypeId, t.Code AS TransactionCode, t.Mode AS TransactionMode, t.Behavior, i.PartnerId, p.Name AS PartnerName,
           i.SupplierDocNo, i.DocumentDate, i.ReceivedDate, i.AccountingDate, i.CurrencyCode, i.ExchangeRate, i.ExchangeRateDate, i.IsVatOnCollection, i.IsReverseCharge,
           i.EInvoiceStatus, i.EInvoiceIndexNo, i.ReversedInvoiceId, i.IsInternalReversal, i.MatchStatus, i.ApprovalStatus, i.PaymentBlockReason, i.[Status],
           i.NetAmount, i.VatAmount, i.TotalAmount, i.NetAmountRon, i.VatAmountRon, i.TotalAmountRon, i.SupplierTotalAmount, i.CostCenterId, i.ProjectId, i.WarehouseId,
           i.ReceiptId, i.Notes, i.ValidatedAt, i.CreatedBy, i.RowVersion, i.RequiredApprovalLevel, i.CurrentApprovalLevel, i.SubmittedBy, i.CreditReason
    FROM purch.SupplierInvoice AS i
    JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    JOIN core.Partner AS p ON p.Id = i.PartnerId
    WHERE i.Id = @Id AND i.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.LineKind, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, it.Id AS ItemId, it.IsStockable, l.UomId, u.Code AS UomCode,
           l.UomFactor, l.Qty, l.QtyBase, l.UnitPrice, l.DiscountPct, l.NetAmount, l.NetAmountRon, l.VatRateId, vr.Code AS VatRateCode, vr.[Percent] AS VatPercent,
           l.VatOperationType, l.DeductiblePct, l.VatAmount, l.VatAmountRon, l.ReceiptVatAmountRon, l.CostCenterId, l.ProjectId, l.SourceDocumentType, l.SourceDocumentId,
           l.SourceLineId, COALESCE(gr.Number, po.Number, si.Number, rt.Number) AS SourceNumber, l.Notes, l.AdvanceInvoiceId,
           l.NonStockAssetKind, l.AssetReleaseReason, l.ReceiptNetAmountRon
    FROM purch.SupplierInvoiceLine AS l
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    JOIN core.VatRate AS vr ON vr.Id = l.VatRateId
    LEFT JOIN purch.GoodsReceipt AS gr ON l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND gr.Id = l.SourceDocumentId
    LEFT JOIN purch.PurchaseOrder AS po ON l.SourceDocumentType = 'Purchasing.PurchaseOrder' AND po.Id = l.SourceDocumentId
    LEFT JOIN purch.SupplierInvoice AS si ON l.SourceDocumentType = 'Purchasing.SupplierInvoice' AND si.Id = l.SourceDocumentId
    LEFT JOIN purch.SupplierReturn AS rt ON l.SourceDocumentType = 'Purchasing.SupplierReturn' AND rt.Id = l.SourceDocumentId
    WHERE l.InvoiceId = @Id AND i.CompanyId = @CompanyId
    ORDER BY l.LineNumber;

    SELECT x.VatRateId, vr.Code AS VatRateCode, vr.[Percent] AS VatPercent, x.VatOperationType, x.BaseAmount, x.VatCalculated, x.VatDocument, x.VatAmount
    FROM purch.SupplierInvoiceVat AS x
    JOIN purch.SupplierInvoice AS i ON i.Id = x.InvoiceId
    JOIN core.VatRate AS vr ON vr.Id = x.VatRateId
    WHERE x.InvoiceId = @Id AND i.CompanyId = @CompanyId
    ORDER BY vr.[Percent] DESC, x.VatOperationType;

    SELECT s.Seq, s.DueDate, s.Amount
    FROM purch.SupplierInvoiceSchedule AS s
    JOIN purch.SupplierInvoice AS i ON i.Id = s.InvoiceId
    WHERE s.InvoiceId = @Id AND i.CompanyId = @CompanyId
    ORDER BY s.Seq;

    -- Repartizarile si potrivirea liniilor (A5.2).
    SELECT x.LineId, x.CostCenterId, x.ProjectId, x.Pct, x.Amount, x.AmountRon
    FROM purch.SupplierInvoiceLineSplit AS x
    JOIN purch.SupplierInvoiceLine AS l ON l.Id = x.LineId
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId
    WHERE l.InvoiceId = @Id AND i.CompanyId = @CompanyId
    ORDER BY l.LineNumber, x.Id;

    SELECT m.Id, m.LineId, m.OrderLineId, m.ReceiptLineId, m.MatchedQty, m.OrderPrice, m.ReceiptPrice, m.InvoicePrice, m.QtyDiff, m.PriceDiffAmountRon, m.Result,
           m.Decision, m.Reason, m.DecidedBy, m.DecidedAt, m.LandedCostId
    FROM purch.SupplierInvoiceMatch AS m
    JOIN purch.SupplierInvoiceLine AS l ON l.Id = m.LineId
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId
    WHERE l.InvoiceId = @Id AND i.CompanyId = @CompanyId
    ORDER BY l.LineNumber;
END;
