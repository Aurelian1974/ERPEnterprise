CREATE OR ALTER PROCEDURE fin.usp_PeriodBalance_Build
    @CompanyId  int,
    @PeriodId   int
AS
BEGIN
    -- Soldurile lunare materializate ale unei luni (C5 3.1; Fin 1.26), pe planul romanesc: sterge randurile lunii si le reface din
    -- notele validate (si stornate) ale lunii, pe cont, partener, centru de cost, proiect si moneda. Rulajele notelor de inchidere (SourceKind 4,
    -- fara nota impozitului pe profit) si notele de deschidere din prima zi a anului (SourceKind 5) au coloanele lor, ca in fin.usp_Balance_Get.
    -- Apelata in tranzactia schimbarii starii lunii (fin.usp_AccountingPeriod_SetStatus); nu intoarce nimic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Start date, @End date, @YearStart date, @RunId bigint;
    SELECT @Start = p.StartDate, @End = p.EndDate, @YearStart = y.StartDate,
        @RunId = (SELECT MAX(r.Id) FROM fin.PeriodCloseRun AS r WHERE r.PeriodId = p.Id)
    FROM fin.AccountingPeriod AS p JOIN fin.FiscalYear AS y ON y.Id = p.FiscalYearId WHERE p.Id = @PeriodId AND p.CompanyId = @CompanyId;
    IF @Start IS NULL
        THROW 51901, N'Perioada nu există.', 1;

    DECLARE @Statutory int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

    DELETE FROM fin.AccountPeriodBalance
    WHERE CompanyId = @CompanyId AND ChartId = @Statutory AND PeriodYear = YEAR(@Start) AND PeriodMonth = MONTH(@Start);

    INSERT INTO fin.AccountPeriodBalance (CompanyId, ChartId, PeriodYear, PeriodMonth, AccountId, PartnerId, CostCenterId, ProjectId, CurrencyCode,
        OpeningDebitRon, OpeningCreditRon, DebitRon, CreditRon, ClosingDebitRon, ClosingCreditRon, DebitCurrency, CreditCurrency, BuiltFromRunId)
    SELECT @CompanyId, @Statutory, YEAR(@Start), MONTH(@Start), l.AccountId, l.PartnerId, l.CostCenterId, l.ProjectId, l.CurrencyCode,
        SUM(CASE WHEN x.Part = 1 THEN l.DebitRon ELSE 0 END), SUM(CASE WHEN x.Part = 1 THEN l.CreditRon ELSE 0 END),
        SUM(CASE WHEN x.Part = 2 THEN l.DebitRon ELSE 0 END), SUM(CASE WHEN x.Part = 2 THEN l.CreditRon ELSE 0 END),
        SUM(CASE WHEN x.Part = 3 THEN l.DebitRon ELSE 0 END), SUM(CASE WHEN x.Part = 3 THEN l.CreditRon ELSE 0 END),
        SUM(CASE WHEN l.Side = 1 THEN l.AmountCurrency END), SUM(CASE WHEN l.Side = 2 THEN l.AmountCurrency END), @RunId
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    CROSS APPLY (SELECT CASE WHEN e.SourceKind = 5 AND e.AccountingDate = @YearStart THEN 1
                             WHEN e.SourceKind = 4 AND ISNULL(e.SourceDocumentType, '') <> 'Finance.ProfitTax' THEN 3 ELSE 2 END AS Part) AS x
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @Start AND @End
    GROUP BY l.AccountId, l.PartnerId, l.CostCenterId, l.ProjectId, l.CurrencyCode;

    UPDATE fin.AccountingPeriod SET BalancesBuiltAt = SYSUTCDATETIME() WHERE Id = @PeriodId;
END;
