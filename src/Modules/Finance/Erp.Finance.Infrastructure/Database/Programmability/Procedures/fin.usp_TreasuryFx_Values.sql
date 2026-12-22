CREATE OR ALTER PROCEDURE fin.usp_TreasuryFx_Values
    @CompanyId  int,
    @AsOf       date,
    @AccountId  int = NULL
AS
BEGIN
    -- Valoarea contabila in lei a conturilor de trezorerie in valuta la o data (F4 3.4): soldul in valuta si valoarea lui in lei = soldul de
    -- deschidere si fiecare miscare la cursul BNR folosit in ziua ei, adica ultimul cu data strict anterioara (02.01, 4.3): liniile de
    -- extras; documentele de casa validate si stornate, cu valoarea lor in lei; plus diferentele reevaluarilor validate pana la data si diferentele de iesire din cont (Source = 3, F4 3.4, scrise numai cu Fin.Fx.RealizeOnTreasuryOutflow) pana la data. MissingRates = cate miscari nu au curs (valoarea in lei nu e completa).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Suma x curs: operanzii adusi la decimal(19,2) si decimal(18,8), ca produsul sa ajunga intreg (10 zecimale) la core.fn_RoundMagnitude. Cursul pe unitate (Rate / Multiplier) e exact la 8 zecimale pana la multiplicatorul 100 (R112).

    SELECT a.Id AS TreasuryAccountId, a.Code, a.Kind, a.CurrencyCode,
        ISNULL(a.GlAccountCode, CASE WHEN a.Kind = 2 THEN N'5314' ELSE N'5124' END) AS GlAccountCode,
        ISNULL(bo.Opening, 0) + ISNULL(bl.Amount, 0) + ISNULL(co.Opening, 0) + ISNULL(cd.Amount, 0) AS Balance,
        ISNULL(bo.OpeningRon, 0) + ISNULL(bl.AmountRon, 0) + ISNULL(co.OpeningRon, 0) + ISNULL(cd.AmountRon, 0) + ISNULL(rv.Ron, 0) + ISNULL(ro.Ron, 0) AS CarryingAmountRon,
        ISNULL(bl.Missing, 0) + CASE WHEN bo.Opening <> 0 AND bo.OpeningRon IS NULL THEN 1 ELSE 0 END
            + CASE WHEN co.Opening <> 0 AND co.OpeningRon IS NULL THEN 1 ELSE 0 END AS MissingRates
    FROM fin.TreasuryAccount AS a
    -- Soldul de deschidere al primului extras, la cursul zilei dinaintea lui.
    OUTER APPLY (SELECT TOP (1) s.OpeningBalance AS Opening, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(CAST(s.OpeningBalance AS decimal(19,2)) * CAST(r.PerUnit AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd) AS OpeningRon
                 FROM fin.BankStatement AS s
                 OUTER APPLY (SELECT TOP (1) x.Rate / x.Multiplier AS PerUnit FROM core.ExchangeRate AS x
                              WHERE x.CurrencyCode = a.CurrencyCode AND x.RateDate < s.PeriodFrom ORDER BY x.RateDate DESC) AS r
                 WHERE s.TreasuryAccountId = a.Id AND s.PeriodFrom <= @AsOf
                 ORDER BY s.PeriodFrom, s.Id) AS bo
    OUTER APPLY (SELECT SUM(l.Amount) AS Amount, SUM(v.AmountRon) AS AmountRon, SUM(CASE WHEN r.PerUnit IS NULL THEN 1 ELSE 0 END) AS Missing
                 FROM fin.BankStatementLine AS l
                 OUTER APPLY (SELECT TOP (1) x.Rate / x.Multiplier AS PerUnit FROM core.ExchangeRate AS x
                              WHERE x.CurrencyCode = a.CurrencyCode AND x.RateDate < l.BookingDate ORDER BY x.RateDate DESC) AS r
                 CROSS APPLY (SELECT CAST(rnd.Amount AS decimal(19,2)) AS AmountRon FROM core.fn_RoundMagnitude(CAST(l.Amount AS decimal(19,2)) * CAST(r.PerUnit AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd) AS v
                 WHERE l.TreasuryAccountId = a.Id AND l.BookingDate <= @AsOf) AS bl
    OUTER APPLY (SELECT TOP (1) d.OpeningBalance AS Opening, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(CAST(d.OpeningBalance AS decimal(19,2)) * CAST(r.PerUnit AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd) AS OpeningRon
                 FROM fin.CashRegisterDay AS d
                 OUTER APPLY (SELECT TOP (1) x.Rate / x.Multiplier AS PerUnit FROM core.ExchangeRate AS x
                              WHERE x.CurrencyCode = a.CurrencyCode AND x.RateDate < d.[Day] ORDER BY x.RateDate DESC) AS r
                 WHERE d.TreasuryAccountId = a.Id AND d.[Day] <= @AsOf
                 ORDER BY d.[Day]) AS co
    OUTER APPLY (SELECT SUM(CASE WHEN c.Kind = 3 THEN -c.TotalAmount ELSE c.TotalAmount END) AS Amount,
                        SUM(CASE WHEN c.Kind = 3 THEN -c.TotalAmountRon ELSE c.TotalAmountRon END) AS AmountRon
                 FROM fin.CashDocument AS c
                 WHERE c.TreasuryAccountId = a.Id AND c.Status IN (2, 3) AND c.DocumentDate <= @AsOf) AS cd
    OUTER APPLY (SELECT SUM(l.DifferenceRon) AS Ron FROM fin.FxRevaluationLine AS l
                 JOIN fin.FxRevaluationRun AS r ON r.Id = l.RunId AND r.Status = 2 AND r.RevaluationDate <= @AsOf
                 WHERE l.TreasuryAccountId = a.Id) AS rv
    OUTER APPLY (SELECT SUM(x.DifferenceRon) AS Ron FROM fin.FxDifference AS x
                 JOIN fin.BankStatementLinePart AS p ON p.Id = x.BankStatementLinePartId
                 JOIN fin.BankStatementLine AS l ON l.Id = p.BankStatementLineId
                 WHERE x.CompanyId = @CompanyId AND x.Source = 3 AND x.DifferenceDate <= @AsOf AND l.TreasuryAccountId = a.Id) AS ro
    WHERE a.CompanyId = @CompanyId AND a.CurrencyCode <> 'RON' AND (@AccountId IS NULL OR a.Id = @AccountId)
    ORDER BY a.Code;
END;
