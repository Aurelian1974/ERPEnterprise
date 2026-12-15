CREATE OR ALTER PROCEDURE fin.usp_ProfitTax_Data
    @CompanyId  int,
    @Year       smallint,
    @Quarter    tinyint
AS
BEGIN
    -- Datele fisei de calcul (C4 3.6; C4.6b): rulajele cumulate de la inceputul anului financiar pana la sfarsitul trimestrului ale conturilor din
    -- clasele 6 si 7 pe tratamentul fiscal (1 deductibil, 2 nedeductibil, 3 protocol, 4 neimpozabil, 5 social, 6 sponsorizari), fara 691 si 698
    -- si fara notele de inchidere a claselor 6 si 7; apoi perioada, starea ultimei luni, regimul si cota firmei in vigoare la sfarsitul
    -- trimestrului (fin.ProfitTaxRegime, altfel setarile vechi), impozitul trimestrelor anterioare, bazele limitelor (salariile 641, cifra de
    -- afaceri neta 70x), cursul EUR de la sfarsitul anului precedent (plafonul microintreprinderii); randurile manuale ale fisei existente;
    -- conturile notei; regulile in vigoare; rezultatul fiscal si pierderea recuperata ale anilor anteriori (fisele trimestrului 4).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @YearStart date, @YearId int;
    SELECT @YearId = Id, @YearStart = StartDate FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND Year = @Year;
    IF @YearId IS NULL
        THROW 51901, N'Anul financiar nu există.', 1;
    DECLARE @QuarterEnd date = EOMONTH(DATEADD(MONTH, 3 * @Quarter - 1, @YearStart));
    DECLARE @Statutory int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

    SELECT l.EntryId, a.Code, a.TaxTreatment, l.DebitRon - l.CreditRon AS Net
    INTO #Lines
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId AND a.ChartId = @Statutory
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @QuarterEnd
      AND LEFT(a.Code, 1) IN (N'6', N'7') AND a.Code NOT LIKE N'691%' AND a.Code NOT LIKE N'698%'
      AND NOT EXISTS (SELECT 1 FROM fin.PeriodClosingEntry AS pc WHERE pc.EntryId = e.Id AND pc.Kind = 2);

    SELECT LEFT(Code, 1) AS Class, TaxTreatment, SUM(Net) AS Net FROM #Lines GROUP BY LEFT(Code, 1), TaxTreatment;

    DECLARE @Regime tinyint, @Rate decimal(5,2), @HasRegime bit = 0;
    SELECT TOP (1) @Regime = Regime, @Rate = Rate, @HasRegime = 1 FROM fin.ProfitTaxRegime
    WHERE CompanyId = @CompanyId AND ValidFrom <= @QuarterEnd ORDER BY ValidFrom DESC;
    IF @HasRegime = 0
        SELECT @Regime = ISNULL(TRY_CAST((SELECT Value FROM fin.CompanySetting WHERE CompanyId = @CompanyId AND Code = N'Fin.Tax.ProfitRegime') AS tinyint), 1),
            @Rate = TRY_CAST((SELECT Value FROM fin.CompanySetting WHERE CompanyId = @CompanyId AND Code = N'Fin.Tax.Rate') AS decimal(5,2));

    SELECT @YearStart AS YearStart, @QuarterEnd AS QuarterEnd,
        (SELECT Status FROM fin.AccountingPeriod WHERE CompanyId = @CompanyId AND EndDate = @QuarterEnd) AS LastMonthStatus,
        @Regime AS Regime, @Rate AS Rate,
        ISNULL((SELECT SUM(ISNULL(PostedAmount, TaxDue)) FROM fin.ProfitTaxComputation WHERE CompanyId = @CompanyId AND Year = @Year AND Quarter < @Quarter), 0)
            AS PriorTax,
        ISNULL((SELECT SUM(Net) FROM #Lines WHERE Code LIKE N'641%'), 0) AS SalaryExpense,
        ISNULL((SELECT -SUM(Net) FROM #Lines WHERE Code LIKE N'70%'), 0) AS NetTurnover,
        (SELECT TOP (1) r.Rate / r.Multiplier FROM core.ExchangeRate AS r
         WHERE r.CurrencyCode = 'EUR' AND r.RateDate <= DATEADD(DAY, -1, @YearStart) ORDER BY r.RateDate DESC) AS EurRate;

    SELECT l.RowCode, l.Amount, l.Reason FROM fin.ProfitTaxComputationLine AS l
    JOIN fin.ProfitTaxComputation AS c ON c.Id = l.ComputationId
    WHERE c.CompanyId = @CompanyId AND c.Year = @Year AND c.Quarter = @Quarter AND l.IsManual = 1;
    SELECT Id, Code FROM fin.GlAccount WHERE ChartId = @Statutory AND Code IN (N'691', N'4411');

    -- Regulile in vigoare la sfarsitul trimestrului: ultima versiune a fiecarui cod.
    SELECT r.Code, r.Value FROM fin.ProfitTaxRule AS r
    WHERE r.ValidFrom = (SELECT MAX(x.ValidFrom) FROM fin.ProfitTaxRule AS x WHERE x.Code = r.Code AND x.ValidFrom <= @QuarterEnd);

    -- Anii anteriori (fisa trimestrului 4): rezultatul fiscal, pierderea recuperata si anii de recuperare a pierderii anului (regula LOSS_YEARS
    -- in vigoare la sfarsitul lui).
    SELECT c.Year, ISNULL(f.Amount, 0) AS FiscalResult, ISNULL(u.Amount, 0) AS LossUsed,
        CAST(ISNULL((SELECT TOP (1) r.Value FROM fin.ProfitTaxRule AS r WHERE r.Code = 'LOSS_YEARS' AND r.ValidFrom <= DATEFROMPARTS(c.Year, 12, 31)
                     ORDER BY r.ValidFrom DESC), 7) AS int) AS RecoveryYears
    FROM fin.ProfitTaxComputation AS c
    LEFT JOIN fin.ProfitTaxComputationLine AS f ON f.ComputationId = c.Id AND f.RowCode = 'FISCAL_RESULT'
    LEFT JOIN fin.ProfitTaxComputationLine AS u ON u.ComputationId = c.Id AND u.RowCode = 'LOSS'
    WHERE c.CompanyId = @CompanyId AND c.Quarter = 4 AND c.Year < @Year
    ORDER BY c.Year;
END;
