CREATE OR ALTER PROCEDURE sales.usp_Credit_OpenAmounts
    @CompanyId int,
    @PartnerId int
AS
BEGIN
    -- Partea din expunerea clientului care sta in vanzari (02.03, V1 4.3), in lei, cu TVA: avizele validate si nefacturate (grupul INVOICE) si restul
    -- de livrat al comenzilor confirmate. Soldul de incasat vine din F3 prin IPartnerBalanceQueries (SQL-16), nu de aici. Comenzile si avizele vin cu
    -- V3.2 si V4.1, care completeaza aceasta procedura; pana atunci ambele sunt 0.
    SET NOCOUNT ON;

    SELECT CAST(0 AS decimal(19,4)) AS UninvoicedDeliveriesRon, CAST(0 AS decimal(19,4)) AS OpenOrdersRon;
END;
