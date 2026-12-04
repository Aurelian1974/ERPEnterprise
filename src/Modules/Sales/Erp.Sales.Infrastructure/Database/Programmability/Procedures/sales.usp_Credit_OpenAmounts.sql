CREATE OR ALTER PROCEDURE sales.usp_Credit_OpenAmounts
    @CompanyId int,
    @PartnerId int
AS
BEGIN
    -- Partea din expunerea clientului care sta in vanzari (02.03, V1 4.3), in lei, cu TVA: avizele validate si nefacturate (grupul INVOICE) si restul
    -- de livrat al comenzilor confirmate (V3.2: valoarea liniei cu TVA, la cursul comenzii, proportional cu restul deschis). Soldul de incasat vine din F3
    -- prin IPartnerBalanceQueries (SQL-16), nu de aici. Avizele vin cu V4.1, care completeaza aceasta procedura; pana atunci sunt 0.
    SET NOCOUNT ON;

    SELECT CAST(0 AS decimal(19,4)) AS UninvoicedDeliveriesRon,
           CAST(ISNULL((SELECT SUM((l.NetAmount + l.VatAmount) * o.ExchangeRate * (l.QtyBase - l.ClosedQtyBase) / l.QtyBase)
                        FROM sales.SalesOrder AS o
                        JOIN sales.SalesOrderLine AS l ON l.SalesOrderId = o.Id AND l.LineKind = 1 AND l.ClosedQtyBase < l.QtyBase
                        WHERE o.CompanyId = @CompanyId AND o.PartnerId = @PartnerId AND o.[Status] = 3), 0) AS decimal(19,4)) AS OpenOrdersRon;
END;
