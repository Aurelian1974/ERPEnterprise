CREATE OR ALTER PROCEDURE sales.usp_SalesBacklog_Forecast
    @CompanyId int,
    @From      date,
    @To        date
AS
BEGIN
    -- Incasarile asteptate pentru F5 (02.03, V3 6): pe comenzile confirmate, restul deschis al fiecarei livrari cu TVA (valoarea liniei × rest / cantitate),
    -- la data promisa (sau ceruta) + termenul de plata al comenzii, micsorat cu partea acoperita de proformele emise ale comenzii (avansurile se incaseaza
    -- pe proforma); comenzile cu CreditHold au IsOnHold. Pe proformele emise si neincasate integral, restul la scadenta (IsAdvance pentru avans). Datele
    -- trecute (restante) apasa pe @From. Cele dupa @To nu intra.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Covered AS (
        SELECT SalesOrderId, SUM(TotalAmount) AS Amount
        FROM sales.SalesProforma
        WHERE CompanyId = @CompanyId AND SalesOrderId IS NOT NULL AND [Status] IN (3, 4)
        GROUP BY SalesOrderId
    ),
    Orders AS (
        SELECT o.Id, o.Number, o.PartnerId, o.CurrencyCode, o.ExchangeRate, o.CreditHold,
               CASE WHEN d.[Date] < @From THEN @From ELSE d.[Date] END AS ExpectedDate,
               (l.NetAmount + l.VatAmount) * x.OpenQtyBase / l.QtyBase
                 * CASE WHEN o.TotalAmount <= 0 OR ISNULL(c.Amount, 0) >= o.TotalAmount THEN 0 ELSE 1 - ISNULL(c.Amount, 0) / o.TotalAmount END AS Amount
        FROM sales.fn_SalesOrderOpenSchedule(@CompanyId) AS x
        JOIN sales.SalesOrder AS o ON o.Id = x.SalesOrderId
        JOIN sales.SalesOrderLine AS l ON l.Id = x.LineId
        LEFT JOIN Covered AS c ON c.SalesOrderId = o.Id
        CROSS APPLY (SELECT DATEADD(DAY, o.PaymentTermDays, ISNULL(x.PromisedDate, x.RequestedDate)) AS [Date]) AS d
        WHERE x.OpenQtyBase > 0 AND d.[Date] <= @To
    )
    SELECT Id AS DocumentId, CAST(2 AS tinyint) AS DocumentType, Number, PartnerId, CurrencyCode, CAST(ROUND(SUM(Amount), 2) AS decimal(19,4)) AS AmountWithVat,
           CAST(ROUND(SUM(Amount) * MAX(ExchangeRate), 2) AS decimal(19,4)) AS AmountWithVatRon, ExpectedDate AS ExpectedReceiptDate,
           CAST(0 AS bit) AS IsAdvance, CreditHold AS IsOnHold
    FROM Orders
    GROUP BY Id, Number, PartnerId, CurrencyCode, CreditHold, ExpectedDate
    HAVING ROUND(SUM(Amount), 2) > 0
    UNION ALL
    SELECT p.Id, CAST(3 AS tinyint), p.Number, p.PartnerId, p.CurrencyCode, p.TotalAmount - p.PaidAmount,
           CAST(ROUND((p.TotalAmount - p.PaidAmount) * p.ExchangeRate, 2) AS decimal(19,4)), CASE WHEN p.DueDate < @From THEN @From ELSE p.DueDate END,
           CAST(CASE WHEN p.Kind = 2 THEN 1 ELSE 0 END AS bit), CAST(0 AS bit)
    FROM sales.SalesProforma AS p
    WHERE p.CompanyId = @CompanyId AND p.[Status] = 3 AND p.TotalAmount > p.PaidAmount AND p.DueDate <= @To
    ORDER BY ExpectedReceiptDate, DocumentType, DocumentId;
END;
