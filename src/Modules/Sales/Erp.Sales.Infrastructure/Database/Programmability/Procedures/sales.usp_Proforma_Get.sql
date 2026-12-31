CREATE OR ALTER PROCEDURE sales.usp_Proforma_Get
    @CompanyId int,
    @Id        bigint,
    @UserId    int,
    @Today     date
AS
BEGIN
    -- Proforma cu liniile si incasarile legate active (V3 3.11), doar daca clientul e vizibil utilizatorului (V1 3.8).
    -- @Scope: 1 = utilizatorul vede toti clientii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    IF NOT EXISTS (SELECT 1 FROM sales.SalesProforma AS p WHERE p.Id = @Id AND p.CompanyId = @CompanyId
                   AND (@Scope = 1 OR p.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today))))
        SET @Id = NULL;

    SELECT p.Id, p.Number, p.DocDate, p.DueDate, p.TransactionTypeId, tt.Code AS TransactionCode, p.Kind, p.PartnerId, pa.Name AS PartnerName, p.SalesOrderId,
           o.Number AS SalesOrderNumber, p.SalesQuoteId, q.Number AS SalesQuoteNumber, p.AdvancePct, p.AdvanceAmount, p.CurrencyCode, p.ExchangeRate, p.NetAmount,
           p.VatAmount, p.TotalAmount, p.TotalAmountRon, p.PaidAmount, p.[Status], p.Email, p.Note, p.IssuedAt, p.CancelledAt, p.CancelNote, p.CreatedBy,
           u.DisplayName AS CreatedByName, p.RowVersion
    FROM sales.SalesProforma AS p
    JOIN core.TransactionType AS tt ON tt.Id = p.TransactionTypeId
    JOIN core.Partner AS pa ON pa.Id = p.PartnerId
    JOIN core.[User] AS u ON u.Id = p.CreatedBy
    LEFT JOIN sales.SalesOrder AS o ON o.Id = p.SalesOrderId
    LEFT JOIN sales.SalesQuote AS q ON q.Id = p.SalesQuoteId
    WHERE p.Id = @Id;

    SELECT l.Id, l.[LineNo], l.SourceLineId, l.ItemVariantId, v.ItemId, v.Code AS VariantCode, l.UomId, uom.Code AS UomCode, l.Qty, l.UnitPrice, l.[Description],
           l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount
    FROM sales.SalesProformaLine AS l
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.UnitOfMeasure AS uom ON uom.Id = l.UomId
    WHERE l.ProformaId = @Id
    ORDER BY l.[LineNo];

    SELECT y.Id, y.ProformaId, y.SourceModule, y.SourceDocumentId, y.SourceLineId, y.Number, y.PaymentDate, y.Amount, y.AmountRon, y.MatchedBy, y.LinkedAt
    FROM sales.SalesProformaPayment AS y
    WHERE y.ProformaId = @Id AND y.UnlinkedAt IS NULL
    ORDER BY y.PaymentDate, y.Id;
END;
