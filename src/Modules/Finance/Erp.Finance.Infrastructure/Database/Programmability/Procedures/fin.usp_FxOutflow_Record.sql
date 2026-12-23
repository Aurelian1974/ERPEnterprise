CREATE OR ALTER PROCEDURE fin.usp_FxOutflow_Record
    @CompanyId  int,
    @LineIds    nvarchar(max),
    @UserId     int
AS
BEGIN
    -- Diferenta realizata la iesirea din contul in valuta (F4 3.4, 3.2 Source = 3), cand Fin.Fx.RealizeOnTreasuryOutflow e pornita (handler-ul verifica),
    -- dupa validarea liniilor de extras date: pentru fiecare parte a unei linii de iesire din cont in valuta (fara schimb valutar si virament intern,
    -- care au regulile lor), fara diferenta activa pe parte. Iesirea se evalueaza la valoarea contabila medie ponderata a soldului dinaintea liniei
    -- (valoarea in lei a contului minus linia, impartita la soldul fara linie), diferenta = valoarea la cursul BNR al zilei (ultimul strict anterior,
    -- 02.01 4.3) − valoarea contabila a iesirii (pozitiv = castig, 765; negativ = pierdere, 665). Nu se scrie diferenta cand iesirea depaseste soldul
    -- dinainte sau lipseste cursul zilei: totul se regularizeaza atunci la reevaluarea lunara. Partile se prelucreaza in ordinea datei, caci
    -- diferentele scrise intra in valoarea contabila a contului (fin.usp_TreasuryFx_Values). Intoarce diferentele scrise.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Cursul pe unitate (Rate / Multiplier) se tine cu 8 zecimale (decimal(21,8)), exact pana la multiplicatorul 100, ca in fin.usp_TreasuryFx_Values
    -- (inainte decimal(19,6), exact numai la multiplicatorul 1; R112, G98). Partea din valoarea contabila (impartire): deimpartitul adus la
    -- decimal(15,2) x decimal(14,2), ca raportul sa ajunga la functie cu 10 zecimale, nu cu 6; o valoare care nu incape in tipul ingust (TRY_CAST da
    -- NULL) se calculeaza ca inainte, fara eroarea 8115.
    -- Suma x curs: operanzii adusi la decimal(19,2) si decimal(18,8), ca produsul sa ajunga intreg (10 zecimale) la core.fn_RoundMagnitude.

    DECLARE @Parts TABLE (Seq int IDENTITY(1,1) PRIMARY KEY, PartId bigint, AccountId int, CurrencyCode char(3), BookingDate date, PartAmount decimal(19,2),
                          LineAmount decimal(19,2), PerUnit decimal(21,8));
    INSERT INTO @Parts (PartId, AccountId, CurrencyCode, BookingDate, PartAmount, LineAmount, PerUnit)
    SELECT p.Id, a.Id, a.CurrencyCode, l.BookingDate, p.Amount, l.Amount, r.PerUnit
    FROM fin.BankStatementLinePart AS p
    JOIN fin.BankStatementLine AS l ON l.Id = p.BankStatementLineId AND l.MatchStatus = 4 AND l.Amount < 0
    JOIN fin.BankStatement AS s ON s.Id = l.BankStatementId AND s.CompanyId = @CompanyId
    JOIN fin.TreasuryAccount AS a ON a.Id = l.TreasuryAccountId AND a.CurrencyCode <> 'RON'
    JOIN fin.TreasuryOperationType AS t ON t.Id = p.TreasuryOperationTypeId AND t.Code NOT IN (N'BANK-SCHIMB-VALUTAR', N'BANK-TRANSFER-INTERN')
    OUTER APPLY (SELECT TOP (1) x.Rate / x.Multiplier AS PerUnit FROM core.ExchangeRate AS x
                 WHERE x.CurrencyCode = a.CurrencyCode AND x.RateDate < l.BookingDate ORDER BY x.RateDate DESC) AS r
    WHERE p.BankStatementLineId IN (SELECT CAST(j.value AS bigint) FROM OPENJSON(@LineIds) AS j) AND p.Amount < 0
      AND NOT EXISTS (SELECT 1 FROM fin.FxDifference AS x
                      WHERE x.Source = 3 AND x.BankStatementLinePartId = p.Id AND x.IsReversal = 0
                        AND NOT EXISTS (SELECT 1 FROM fin.FxDifference AS rv WHERE rv.ReversalOfId = x.Id))
    ORDER BY l.BookingDate, l.Id, p.Id;

    DECLARE @FxOut TABLE (Id bigint);
    DECLARE @Values TABLE (TreasuryAccountId int PRIMARY KEY, Code nvarchar(30), Kind tinyint, CurrencyCode char(3), GlAccountCode nvarchar(20),
                           Balance decimal(19,2), CarryingAmountRon decimal(19,2), MissingRates int);
    DECLARE @i int = 1, @n int = (SELECT COUNT(*) FROM @Parts);
    DECLARE @PartId bigint, @AccountId int, @Currency char(3), @Date date, @PartAmount decimal(19,2), @LineAmount decimal(19,2), @PerUnit decimal(21,8);
    DECLARE @BalanceBefore decimal(19,2), @CarryingBefore decimal(19,2), @CarryingOut decimal(19,2), @DayValue decimal(19,2);

    WHILE @i <= @n
    BEGIN
        SELECT @PartId = PartId, @AccountId = AccountId, @Currency = CurrencyCode, @Date = BookingDate, @PartAmount = PartAmount, @LineAmount = LineAmount,
               @PerUnit = PerUnit
        FROM @Parts WHERE Seq = @i;

        IF @PerUnit IS NOT NULL
        BEGIN
            DELETE FROM @Values;
            INSERT INTO @Values EXEC fin.usp_TreasuryFx_Values @CompanyId = @CompanyId, @AsOf = @Date, @AccountId = @AccountId;
            SELECT @BalanceBefore = Balance - @LineAmount, @CarryingBefore = CarryingAmountRon - (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(CAST(@LineAmount AS decimal(19,2)) * CAST(@PerUnit AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd) FROM @Values;

            IF @BalanceBefore >= -@PartAmount AND @BalanceBefore > 0 AND @CarryingBefore > 0
            BEGIN
                SET @CarryingOut = (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(ISNULL(TRY_CAST(-@PartAmount AS decimal(15,2)) * TRY_CAST(@CarryingBefore AS decimal(14,2)) / @BalanceBefore, -@PartAmount * @CarryingBefore / @BalanceBefore), @AmountDecimals, @RoundingMode) AS rnd);
                SET @DayValue = (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(CAST(-@PartAmount AS decimal(19,2)) * CAST(@PerUnit AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd);
                IF @DayValue <> @CarryingOut
                    INSERT INTO fin.FxDifference (CompanyId, DifferenceDate, Source, BankStatementLinePartId, CurrencyCode, ForeignAmount, CarryingAmountRon,
                        SettlementAmountRon, DifferenceRon, GlAccountCode, CreatedBy)
                    OUTPUT inserted.Id INTO @FxOut (Id)
                    VALUES (@CompanyId, @Date, 3, @PartId, @Currency, -@PartAmount, @CarryingOut, @DayValue, @DayValue - @CarryingOut,
                            CASE WHEN @DayValue - @CarryingOut > 0 THEN N'765' ELSE N'665' END, @UserId);
            END;
        END;
        SET @i += 1;
    END;

    SELECT x.Id, x.DifferenceDate, x.Source, x.AllocationId, x.PartnerId, x.Role, x.OpenItemId, x.CurrencyCode, x.ForeignAmount, x.DifferenceRon, x.IsIndexed,
        x.GlAccountCode, x.IsReversal,
        CASE x.Source
            WHEN 2 THEN (SELECT t.CounterGlAccountCode FROM fin.BankStatementLinePart AS p JOIN fin.TreasuryOperationType AS t ON t.Id = p.TreasuryOperationTypeId
                         WHERE p.Id = x.BankStatementLinePartId)
            WHEN 3 THEN (SELECT a.GlAccountCode FROM fin.BankStatementLinePart AS p JOIN fin.BankStatementLine AS l ON l.Id = p.BankStatementLineId
                         JOIN fin.TreasuryAccount AS a ON a.Id = l.TreasuryAccountId WHERE p.Id = x.BankStatementLinePartId)
        END AS CounterGlAccountCode
    FROM fin.FxDifference AS x JOIN @FxOut AS f ON f.Id = x.Id;
END;
