CREATE OR ALTER PROCEDURE sales.usp_Invoice_Get
    @CompanyId int,
    @Id        bigint,
    @UserId    int,
    @Today     date
AS
BEGIN
    -- Factura cu liniile, rezumatul TVA si scadentele (02.03, V5 3.1), doar daca clientul e vizibil utilizatorului (V1 3.8; @UserId 0 = fara filtru, pentru
    -- validare). Linia arata avizul si comanda ei; antetul, avizul intern al facturii cu livrare.
    SET NOCOUNT ON;

    DECLARE @Scope tinyint = CASE WHEN @UserId = 0 THEN 1 ELSE (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId)) END;
    IF NOT EXISTS (SELECT 1 FROM sales.SalesInvoice AS i WHERE i.Id = @Id AND i.CompanyId = @CompanyId
                   AND (@Scope = 1 OR i.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today))))
        SET @Id = NULL;

    SELECT i.Id, i.Number, i.DocDate, i.TaxPointDate, i.TransactionTypeId, tt.Code AS TransactionCode, tt.Behavior, i.InvoiceKind, i.PartnerId,
           pa.Name AS PartnerName, pa.FiscalCode AS PartnerFiscalCode, i.PayerPartnerId, i.DeliveryPointId, i.WarehouseId,
           (SELECT TOP (1) d.Id FROM sales.SalesDeliveryNote AS d WHERE d.InvoiceId = i.Id AND d.IsInvoiceDelivery = 1) AS InternalDeliveryNoteId,
           i.CurrencyCode, i.ExchangeRate, i.ExchangeRateDate, i.VatOnCollection, i.PaymentMethodId, i.PaymentTermDays, i.PaymentScheduleTemplateId, i.DueDate,
           i.CustomerOrderRef, i.ContractRef, i.BuyerReference, i.SalesAgentId, i.CostCenterId, i.ProjectId, i.NetAmount, i.VatAmount, i.TotalAmount,
           i.AdvanceSettledAmount, i.AmountDue, i.NetAmountRon, i.VatAmountRon, i.TotalAmountRon, i.CostAmountRon, i.EInvoiceStatus, i.EInvoiceDeadline,
           i.[Status], i.Notes, i.LegalMentions, i.CreatedAt, u.DisplayName AS CreatedByName, i.ValidatedAt, i.RowVersion, i.BillingPlanId,
           i.BillingPeriodFrom, i.BillingPeriodTo, i.AdvanceOrderId, i.ConsignmentReportId, i.EmailedAt, i.EmailTo
    FROM sales.SalesInvoice AS i
    JOIN core.TransactionType AS tt ON tt.Id = i.TransactionTypeId
    JOIN core.Partner AS pa ON pa.Id = i.PartnerId
    JOIN core.[User] AS u ON u.Id = i.CreatedBy
    WHERE i.Id = @Id;

    SELECT l.Id, l.[LineNo], l.SourceKind, l.DeliveryNoteLineId, dl.DeliveryNoteId, d.Number AS DeliveryNoteNumber, l.SalesOrderLineId, ol.SalesOrderId,
           o.Number AS SalesOrderNumber, l.ItemVariantId, v.Code AS VariantCode, COALESCE(l.ServiceText, v.Name) AS [Description],
           CAST(ISNULL(it.IsStockable, 0) AS bit) AS IsStockable, l.UomId, uom.Code AS UomCode, l.Qty, l.QtyBase, l.ListPrice, l.UnitPrice, l.DiscountPct,
           l.VatRateId, l.VatPercent, l.VatCategoryCode, l.VatExemptionReasonId, er.Code AS VatExemptionReasonCode, l.NetAmount, l.VatAmount, l.NetAmountRon,
           l.VatAmountRon, l.CustomerItemCode, l.CnCode, l.DeliveryDate, l.UnitCostRon, l.CostAmountRon, l.ServiceText, l.DeliveryPointId,
           l.BillingPlanLineId, l.ConsignmentReportLineId, l.AdvanceInvoiceId, adv.Number AS AdvanceInvoiceNumber
    FROM sales.SalesInvoiceLine AS l
    JOIN core.UnitOfMeasure AS uom ON uom.Id = l.UomId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS it ON it.Id = v.ItemId
    LEFT JOIN sales.SalesDeliveryNoteLine AS dl ON dl.Id = l.DeliveryNoteLineId
    LEFT JOIN sales.SalesDeliveryNote AS d ON d.Id = dl.DeliveryNoteId
    LEFT JOIN sales.SalesOrderLine AS ol ON ol.Id = l.SalesOrderLineId
    LEFT JOIN sales.SalesOrder AS o ON o.Id = ol.SalesOrderId
    LEFT JOIN core.VatExemptionReason AS er ON er.Id = l.VatExemptionReasonId
    LEFT JOIN sales.SalesInvoice AS adv ON adv.Id = l.AdvanceInvoiceId
    WHERE l.InvoiceId = @Id
    ORDER BY l.[LineNo];

    SELECT VatCategoryCode, VatRate, TaxableAmount, VatAmount, TaxableAmountRon, VatAmountRon, ExemptionReasonCode, ExemptionReasonText
    FROM sales.SalesInvoiceVatSummary WHERE InvoiceId = @Id ORDER BY VatCategoryCode, VatRate DESC;

    SELECT Seq, DueDate, Amount FROM sales.SalesInvoiceDueDate WHERE InvoiceId = @Id ORDER BY Seq;
END;
