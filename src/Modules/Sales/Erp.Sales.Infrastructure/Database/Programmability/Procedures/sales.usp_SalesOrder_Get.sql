CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Get
    @CompanyId int,
    @Id        bigint,
    @UserId    int,
    @Today     date
AS
BEGIN
    -- Comanda cu liniile si livrarile (V3 3.4–3.6, 3.9), doar daca clientul e vizibil utilizatorului (V1 3.8).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    IF NOT EXISTS (SELECT 1 FROM sales.SalesOrder AS o WHERE o.Id = @Id AND o.CompanyId = @CompanyId
                   AND (@Scope = 1 OR o.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today))))
        SET @Id = NULL; -- seturile goale: invizibila sau inexistenta

    SELECT o.Id, o.Number, o.DocDate, o.TransactionTypeId, tt.Code AS TransactionCode, o.SourceQuoteId, q.Number AS SourceQuoteNumber, o.PartnerId,
           p.Name AS PartnerName, o.DeliveryPointId, o.PayerPartnerId, o.SalesAgentId, a.Name AS SalesAgentName, o.SalesChannelId, o.CustomerOrderRef,
           o.CustomerOrderDate, o.CurrencyCode, o.ExchangeRate, o.PriceListId, pl.Code AS PriceListCode, o.PriceDate, o.PaymentTermDays, o.PaymentMethodId,
           o.ShippingMethodId, o.Incoterm, o.IncotermPlace, o.WarehouseId, o.RequestedDate, o.AllowPartialDelivery, o.ReservationPriority, o.AdvancePct,
           o.AdvanceAmount, o.AdvanceHold, o.CreditHold, o.CreditHoldReason, o.[Status], o.Revision, o.ListAmount, o.DiscountAmount, o.NetAmount, o.VatAmount,
           o.TotalAmount, o.NetAmountRon, o.TotalAmountRon, o.ApprovedNetAmountRon, o.ApprovalSourceQuoteId, o.ConfirmedAt, o.NoteToCustomer, o.NoteToWarehouse,
           o.InternalNote, o.ClosedAt, o.CancelledAt, o.CancelReasonId, o.CancelNote, o.ApprovalHold,
           o.RequiredApprovalLevel, o.ImportMessageId, o.AdvanceReleasedAt, o.CreatedBy, u.DisplayName AS CreatedByName, o.RowVersion
    FROM sales.SalesOrder AS o
    JOIN core.TransactionType AS tt ON tt.Id = o.TransactionTypeId
    JOIN core.Partner AS p ON p.Id = o.PartnerId
    JOIN core.[User] AS u ON u.Id = o.CreatedBy
    LEFT JOIN sales.SalesQuote AS q ON q.Id = o.SourceQuoteId
    LEFT JOIN sales.SalesAgent AS a ON a.Id = o.SalesAgentId
    LEFT JOIN sales.PriceList AS pl ON pl.Id = o.PriceListId
    WHERE o.Id = @Id;

    SELECT l.Id, l.[LineNo], l.LineKind AS Kind, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, CAST(ISNULL(i.IsStockable, 0) AS bit) AS IsStockable,
           l.UomId, uom.Code AS UomCode, l.Qty, l.QtyBase, l.[Description], l.ListPrice, l.UnitPrice, l.ManualDiscountPct, l.IsPriceOverridden, l.VatRateId,
           l.VatPercent, l.NetAmount, l.VatAmount, l.WarehouseId, l.QuoteLineId, l.CustomerItemCode, l.MinShelfLifeDays, l.ClosedQtyBase, l.ClosedReasonId,
           ISNULL(dv.DeliveredQtyBase, 0) AS DeliveredQtyBase, ISNULL(dv.ReversedQtyBase, 0) AS ReversedQtyBase, ISNULL(dv.DraftQtyBase, 0) AS DraftDeliveryQtyBase,
           ISNULL(dv.PreparingQtyBase, 0) AS PreparingQtyBase
    FROM sales.SalesOrderLine AS l
    LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.UnitOfMeasure AS uom ON uom.Id = l.UomId
    WHERE l.SalesOrderId = @Id
    ORDER BY l.[LineNo];

    SELECT s.Id, s.LineId, s.Seq, s.RequestedDate, s.Qty, s.QtyBase, s.PromisedDate, s.IsPromiseManual, s.PromiseRiskDate, s.IsInReservationHorizon
    FROM sales.SalesOrderSchedule AS s JOIN sales.SalesOrderLine AS l ON l.Id = s.LineId
    WHERE l.SalesOrderId = @Id
    ORDER BY s.LineId, s.Seq;
END;
