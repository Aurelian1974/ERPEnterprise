CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Un element al inbox-ului e-Factura (02.04, A5 3.1, a5-01): antetul cu furnizorul si factura inregistrata, apoi liniile cu potrivirea si sursa propusa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id, i.SpvIndexNo, i.InvoiceNo, i.IssueDate, i.SupplierFiscalCode, i.SupplierName, i.PartnerId, p.Name AS PartnerName, i.CurrencyCode, i.TotalAmount,
           i.InvoiceTypeCode, i.[Status], i.InvoiceId, f.Number AS InvoiceNumber, i.ReceivedAt, i.OrderReference, i.DespatchReference, i.BillingReference, i.NetAmount,
           i.VatAmount, i.DueDate, i.StatusReason, i.RowVersion
    FROM purch.EInvoiceInboxItem AS i
    LEFT JOIN core.Partner AS p ON p.Id = i.PartnerId
    LEFT JOIN purch.SupplierInvoice AS f ON f.Id = i.InvoiceId
    WHERE i.Id = @Id AND i.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber AS [LineNo], l.SellerItemCode, l.BuyerItemCode, l.Gtin, l.Name, l.UneceCode, l.Qty, l.UnitPrice, l.NetAmount, l.VatCategory, l.VatRatePct, l.ItemVariantId,
           v.Code AS VariantCode, v.Name AS VariantName, l.UomId, l.MatchStep, l.Confidence, l.SourceLineType, l.SourceDocumentId, l.SourceLineId,
           COALESCE(gr.Number, po.Number) AS SourceNumber
    FROM purch.EInvoiceInboxLine AS l
    JOIN purch.EInvoiceInboxItem AS i ON i.Id = l.ItemId AND i.CompanyId = @CompanyId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN purch.GoodsReceipt AS gr ON l.SourceLineType = 'Purchasing.GoodsReceipt' AND gr.Id = l.SourceDocumentId
    LEFT JOIN purch.PurchaseOrder AS po ON l.SourceLineType = 'Purchasing.PurchaseOrder' AND po.Id = l.SourceDocumentId
    WHERE l.ItemId = @Id
    ORDER BY l.LineNumber;
END;
