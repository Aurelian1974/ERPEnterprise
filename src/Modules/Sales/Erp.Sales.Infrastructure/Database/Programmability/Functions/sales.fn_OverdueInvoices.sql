CREATE OR ALTER FUNCTION sales.fn_OverdueInvoices (@CompanyId int, @Today date)
RETURNS TABLE
AS
RETURN
    -- Facturile de vanzare restante (V7 3.6, 4.1): validate, cu un rest de incasat si cu o scadenta trecuta pe care incasarile nu o acopera.
    -- SalesInvoice.DueDate e ultima scadenta: dupa ea, orice rest e restant. La o factura in rate (SalesInvoiceDueDate) se socotesc si ratele trecute inaintea
    -- ei, in ordinea scadentei, fata de suma incasata. Toate sumele sunt in moneda facturii. Factura cu totalul zero (acoperita de avans) nu are ce incasa.
    -- CollectedAmount NULL (factura dinaintea coloanei, inca neverificata de jobul zilnic) se socoteste neincasata.
    -- SalesInvoice.Status: 3 validata, inca neincasata integral (4 incasata nu e restanta).
    SELECT i.Id AS InvoiceId, i.SalesAgentId
    FROM sales.SalesInvoice AS i
    WHERE i.CompanyId = @CompanyId AND i.[Status] = 3 AND i.IsReversal = 0 AND i.TotalAmount > ISNULL(i.CollectedAmount, 0)
      AND (i.DueDate < @Today
           OR (SELECT SUM(d.Amount) FROM sales.SalesInvoiceDueDate AS d WHERE d.InvoiceId = i.Id AND d.DueDate < @Today) > ISNULL(i.CollectedAmount, 0));
