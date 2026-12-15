CREATE OR ALTER PROCEDURE sales.usp_Quote_Get
    @CompanyId int,
    @Id        bigint,
    @UserId    int,
    @Today     date
AS
BEGIN
    -- Oferta cu liniile, livrarile cerute si trimiterile (V3 3.1–3.3, 3.7), doar daca clientul e vizibil utilizatorului (V1 3.8).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    IF NOT EXISTS (SELECT 1 FROM sales.SalesQuote AS q WHERE q.Id = @Id AND q.CompanyId = @CompanyId
                   AND (@Scope = 1 OR q.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today))))
        SET @Id = NULL; -- seturile goale: invizibila sau inexistenta

    SELECT q.Id, q.Number, q.DocDate, q.TransactionTypeId, tt.Code AS TransactionCode, q.QuoteKind AS Kind, q.PartnerId, p.Name AS PartnerName,
           CAST(CASE WHEN p.IsCustomer = 1 THEN 0 ELSE 1 END AS bit) AS IsProspect, q.ContactId, c.Name AS ContactName, q.QuoteEmail, q.DeliveryPointId,
           q.SalesAgentId, a.Name AS SalesAgentName, q.SalesChannelId, q.CustomerRfqRef, q.CustomerRfqDate, q.RfqSource, q.CurrencyCode, q.PriceListId,
           pl.Code AS PriceListCode, q.PriceDate, q.PaymentTermDays, q.PaymentMethodId, q.ShippingMethodId, q.Incoterm, q.IncotermPlace, q.WarehouseId,
           q.RequestedDate, q.ValidUntil, q.TentativeReserve, q.[Status], q.Revision, q.ListAmount, q.DiscountAmount, q.NetAmount, q.VatAmount, q.TotalAmount,
           q.NetAmountRon, q.MaxNetAmount, q.MaxNetAmountRon, q.SentAt, q.AcceptedAt, q.AcceptedByContact, q.AcceptanceRef, q.LostAt, q.LostReasonId,
           lr.Name AS LostReasonName, q.CompetitorName, q.CompetitorPriceNote, q.CancelledAt, q.CancelReasonId, q.CancelNote, q.NextFollowUpDate,
           q.NoteToCustomer, q.InternalNote, q.CreatedBy, u.DisplayName AS CreatedByName, q.RowVersion
    FROM sales.SalesQuote AS q
    JOIN core.TransactionType AS tt ON tt.Id = q.TransactionTypeId
    JOIN core.Partner AS p ON p.Id = q.PartnerId
    JOIN core.[User] AS u ON u.Id = q.CreatedBy
    LEFT JOIN core.PartnerContact AS c ON c.Id = q.ContactId
    LEFT JOIN sales.SalesAgent AS a ON a.Id = q.SalesAgentId
    LEFT JOIN sales.PriceList AS pl ON pl.Id = q.PriceListId
    LEFT JOIN sales.ReasonCode AS lr ON lr.Id = q.LostReasonId
    WHERE q.Id = @Id;

    SELECT l.Id, l.[LineNo], l.LineKind AS Kind, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, CAST(ISNULL(i.IsStockable, 0) AS bit) AS IsStockable,
           l.UomId, uom.Code AS UomCode, l.Qty, l.QtyBase, l.[Description], l.AlternativeGroup, l.IsPrincipal, l.IsOptional, l.ListPrice, l.UnitPrice,
           l.ManualDiscountPct, l.IsPriceOverridden, l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount, l.CustomerItemCode, l.LeadTimeText, l.IsAccepted,
           l.AcceptedQty
    FROM sales.SalesQuoteLine AS l
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.UnitOfMeasure AS uom ON uom.Id = l.UomId
    WHERE l.QuoteId = @Id
    ORDER BY l.[LineNo];

    SELECT s.Id, s.LineId, s.Seq, s.RequestedDate, s.Qty
    FROM sales.SalesQuoteSchedule AS s JOIN sales.SalesQuoteLine AS l ON l.Id = s.LineId
    WHERE l.QuoteId = @Id
    ORDER BY s.LineId, s.Seq;

    SELECT s.Id, s.Revision, s.Channel, s.Recipient, s.SentAt, u.DisplayName AS SentByName, s.AttachmentId
    FROM sales.SalesDocumentSend AS s JOIN core.[User] AS u ON u.Id = s.SentBy
    WHERE s.DocumentType = 1 AND s.DocumentId = @Id
    ORDER BY s.SentAt DESC, s.Id DESC;
END;
