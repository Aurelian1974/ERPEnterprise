CREATE OR ALTER FUNCTION fin.fn_PaymentOrder_DraftedItems (@CompanyId int)
RETURNS TABLE
AS
RETURN
    -- Partidele aflate pe ordinele de plata in ciorna ale firmei si cat acopera fiecare ordin din restul lor (02.02, F2 3.6; R245). Referinta liniei e
    -- „OI:<id partida>”, una sau mai multe, despartite prin virgula; suma liniei le acopera pe rand, in ordinea scrisa, ca la validare. Intre monede
    -- diferite sau la o factura indexata la o valuta nu se stie inainte de validare cat acopera suma: ordinul conteaza cu tot restul.
    -- PaymentOrder.Status 1 = ciorna; dupa validare, plata e deja scazuta din restul facturii (F3).
    SELECT x.PaymentOrderId, x.OpenItemId,
        SUM(CASE WHEN x.IsUnknown = 1 OR x.Remaining > x.Rest THEN x.Rest WHEN x.Remaining > 0 THEN x.Remaining ELSE 0 END) AS Amount
    FROM (SELECT o.Id AS PaymentOrderId, i.Id AS OpenItemId, ABS(i.OpenAmount) AS Rest,
              CASE WHEN o.CurrencyCode <> i.CurrencyCode OR i.IndexCurrencyCode IS NOT NULL THEN 1 ELSE 0 END AS IsUnknown,
              l.Amount - ISNULL(SUM(ABS(i.OpenAmount)) OVER (PARTITION BY l.Id ORDER BY v.ordinal ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS Remaining
          FROM fin.PaymentOrder AS o
          JOIN fin.PaymentOrderLine AS l ON l.PaymentOrderId = o.Id
          CROSS APPLY STRING_SPLIT(l.SettlementRef, N',', 1) AS v
          JOIN fin.OpenItem AS i ON i.Id = TRY_CAST(SUBSTRING(LTRIM(v.value), 4, 20) AS bigint) AND i.CompanyId = o.CompanyId
          WHERE o.CompanyId = @CompanyId AND o.Status = 1 AND LTRIM(v.value) LIKE N'OI:%') AS x
    GROUP BY x.PaymentOrderId, x.OpenItemId;
