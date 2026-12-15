CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_OrderLines
    @CompanyId int,
    @LineIds   nvarchar(max)
AS
BEGIN
    -- Liniile de comanda cerute de avizul din comanda (02.03, V4 3.3): antetul comenzii (client, punct de livrare, gestiune, moneda, opririle), linia cu
    -- pretul si valorile ei (copiate proportional, V2 regula 8), restul deschis (cantitatea fara partea inchisa si livrarea neta) cat e deja in avize ciorna si cat e in pregatire pe dispozitii (V4 3.1); masa bruta pe unitatea de baza.
    -- Doar liniile de articol ale comenzilor firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT o.Id AS SalesOrderId, o.Number AS SalesOrderNumber, o.[Status] AS OrderStatus, o.PartnerId, o.DeliveryPointId, o.PayerPartnerId,
           ISNULL(l.WarehouseId, o.WarehouseId) AS WarehouseId, o.CurrencyCode, o.ExchangeRate, o.CustomerOrderRef, o.ShippingMethodId, o.CreditHold,
           o.AdvanceHold, o.ApprovalHold, l.Id AS LineId, l.ItemVariantId, CAST(ISNULL(i.IsStockable, 0) AS bit) AS IsStockable, l.UomId, l.Qty, l.QtyBase,
           l.ListPrice, l.UnitPrice, l.ManualDiscountPct, l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount, l.CustomerItemCode, l.MinShelfLifeDays,
           CAST(CASE WHEN l.QtyBase - l.ClosedQtyBase - ISNULL(dv.DeliveredQtyBase, 0) < 0 THEN 0
                     ELSE l.QtyBase - l.ClosedQtyBase - ISNULL(dv.DeliveredQtyBase, 0) END AS decimal(19,6)) AS OpenQtyBase,
           ISNULL(dv.DraftQtyBase, 0) AS DraftQtyBase, ISNULL(dv.PreparingQtyBase, 0) AS PreparingQtyBase, o.AllowPartialDelivery, o.ReservationPriority,
           ISNULL(i.GrossWeightKg, 0) AS UnitGrossWeightKg
    FROM sales.SalesOrderLine AS l
    JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
    WHERE o.CompanyId = @CompanyId AND l.LineKind = 1 AND l.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@LineIds));
END;
