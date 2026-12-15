CREATE OR ALTER PROCEDURE sales.usp_Credit_OpenAmounts
    @CompanyId int,
    @PartnerId int
AS
BEGIN
    -- Partea din expunerea clientului care sta in vanzari (02.03, V1 4.3), in lei, cu TVA: avizele validate si nefacturate (grupul INVOICE) si restul
    -- de livrat al comenzilor confirmate (V3.2: valoarea liniei cu TVA, la cursul comenzii, proportional cu restul deschis). Soldul de incasat vine din F3
    -- prin IPartnerBalanceQueries (SQL-16), nu de aici. Avizele (V4.1): valoarea cu TVA in lei a avizelor validate, minus stornarile lor; facturarea lor (V5)
    -- o va scadea prin legaturile INVOICE. Restul comenzilor scade si ce s-a livrat net.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(ISNULL((SELECT SUM(CASE WHEN d.IsReversal = 1 THEN -d.TotalAmountRon ELSE d.TotalAmountRon END)
                        FROM sales.SalesDeliveryNote AS d
                        WHERE d.CompanyId = @CompanyId AND d.PartnerId = @PartnerId AND d.IsInvoiceDelivery = 0 AND d.[Status] IN (3, 6, 7, 8)), 0)
                AS decimal(19,4)) AS UninvoicedDeliveriesRon,
           CAST(ISNULL((SELECT SUM((l.NetAmount + l.VatAmount) * o.ExchangeRate * (l.QtyBase - l.ClosedQtyBase - ISNULL(dv.DeliveredQtyBase, 0)) / l.QtyBase)
                        FROM sales.SalesOrder AS o
                        JOIN sales.SalesOrderLine AS l ON l.SalesOrderId = o.Id AND l.LineKind = 1
                        LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
                        WHERE o.CompanyId = @CompanyId AND o.PartnerId = @PartnerId AND o.[Status] = 3
                          AND l.ClosedQtyBase + ISNULL(dv.DeliveredQtyBase, 0) < l.QtyBase), 0) AS decimal(19,4)) AS OpenOrdersRon;
END;
