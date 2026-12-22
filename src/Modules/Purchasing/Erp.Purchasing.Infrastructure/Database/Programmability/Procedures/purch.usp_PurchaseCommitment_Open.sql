CREATE OR ALTER PROCEDURE purch.usp_PurchaseCommitment_Open
    @CompanyId int,
    @From      date,
    @To        date
AS
BEGIN
    -- Angajamentele la furnizor pentru prognoza F5 (02.04, A3 4.8: IPurchaseCommitments): valoarea comandata si inca nefacturata, cu TVA, a comenzilor
    -- „Trimisa” (neconfirmata) si „Confirmata”. Nefacturat = cantitatea de baza − facturata (legaturile INVOICE active) − inchisa manual, repartizat pe livrari in
    -- ordinea datelor (o factura acopera intai livrarile cele mai apropiate, ca in IPurchaseOrderSupply); linia inchisa nu angajeaza nimic. Un rand pe comanda si
    -- data a platii: partea de avans (AdvancePct) la data comenzii, restul la data asteptata a livrarii (cea confirmata, altfel cea ceruta) + PaymentTermDays.
    -- Restantele (data < @From) se intorc ca atare; se taie doar ce depaseste @To. Suma in lei foloseste cursul comenzii (NetAmountRon / NetAmount).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    WITH Sched AS (
        SELECT o.Id AS OrderId, o.Number, o.PartnerId, o.CurrencyCode, o.DocDate, o.PaymentTermDays, o.AdvancePct, o.[Status],
               CASE WHEN o.NetAmount = 0 THEN CAST(1 AS decimal(19,8)) ELSE CAST(o.NetAmountRon / o.NetAmount AS decimal(19,8)) END AS Rate,
               l.QtyBase, l.NetAmount * (1 + v.[Percent] / 100.0) AS LineTotal, s.ExpectedDate,
               ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id
                         AND d.ConsumptionGroup = 'INVOICE' AND d.State = 2), 0)
             + ISNULL((SELECT c.ClosedQty FROM core.DocumentLineClosure AS c WHERE c.SourceDocumentType = 'Purchasing.PurchaseOrder' AND c.SourceLineId = l.Id
                         AND c.ConsumptionGroup = 'RECEIVE' AND c.ReopenedAt IS NULL), 0) AS Used,
               SUM(s.Qty * l.QtyBase / l.Qty) OVER (PARTITION BY l.Id ORDER BY s.RequestedDate, s.Seq ROWS UNBOUNDED PRECEDING) AS CumBase,
               s.Qty * l.QtyBase / l.Qty AS SchedBase
        FROM purch.PurchaseOrder AS o
        JOIN purch.PurchaseOrderLine AS l ON l.OrderId = o.Id
        JOIN purch.PurchaseOrderSchedule AS s ON s.LineId = l.Id
        JOIN core.VatRate AS v ON v.Id = l.VatRateId
        WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 6) AND l.IsClosed = 0
    ), Rest AS (
        SELECT x.*, CASE WHEN x.CumBase - x.Used <= 0 THEN 0 WHEN x.CumBase - x.Used >= x.SchedBase THEN x.SchedBase ELSE x.CumBase - x.Used END AS RestBase
        FROM Sched AS x
    ), Amounts AS (
        SELECT r.OrderId, r.Number, r.PartnerId, r.CurrencyCode, r.DocDate, r.PaymentTermDays, r.AdvancePct, r.Rate, r.[Status], r.ExpectedDate,
               SUM(r.RestBase * r.LineTotal / r.QtyBase) AS Amount
        FROM Rest AS r
        WHERE r.RestBase > 0
        GROUP BY r.OrderId, r.Number, r.PartnerId, r.CurrencyCode, r.DocDate, r.PaymentTermDays, r.AdvancePct, r.Rate, r.[Status], r.ExpectedDate
    ), Pay AS (
        SELECT a.OrderId, a.Number, a.PartnerId, a.CurrencyCode, a.Rate, a.[Status], a.DocDate AS PayDate, CAST(1 AS bit) AS IsAdvance, a.Amount * a.AdvancePct / 100 AS Amount
        FROM Amounts AS a WHERE a.AdvancePct > 0
        UNION ALL
        SELECT a.OrderId, a.Number, a.PartnerId, a.CurrencyCode, a.Rate, a.[Status], DATEADD(DAY, a.PaymentTermDays, a.ExpectedDate), CAST(0 AS bit),
               a.Amount * (100 - a.AdvancePct) / 100
        FROM Amounts AS a WHERE a.AdvancePct < 100
    )
    SELECT p.OrderId, p.Number, p.PartnerId, p.CurrencyCode, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(SUM(p.Amount), @AmountDecimals, @RoundingMode) AS rnd) AS AmountWithVat,
           (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(SUM(p.Amount) AS decimal(19,6)) * CAST(MAX(p.Rate) AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd) AS AmountWithVatRon, p.PayDate AS ExpectedPaymentDate, p.IsAdvance,
           CAST(CASE WHEN p.[Status] = 3 THEN 1 ELSE 0 END AS bit) AS IsConfirmed
    FROM Pay AS p
    WHERE p.PayDate <= @To
    GROUP BY p.OrderId, p.Number, p.PartnerId, p.CurrencyCode, p.PayDate, p.IsAdvance, p.[Status]
    HAVING (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(SUM(p.Amount), @AmountDecimals, @RoundingMode) AS rnd) > 0
    ORDER BY p.PayDate, p.OrderId;
END;
