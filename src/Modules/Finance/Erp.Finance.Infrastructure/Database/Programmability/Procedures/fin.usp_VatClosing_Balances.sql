CREATE OR ALTER PROCEDURE fin.usp_VatClosing_Balances
    @CompanyId  int,
    @Start      date,
    @End        date
AS
BEGIN
    -- Datele pasului VAT_CLOSING (C3 3.3, 3.5; C4 3.4; C4.3b): daca luna e ultima a perioadei de TVA a firmei, inceputul perioadei de TVA si
    -- soldurile 4427 (creditor) si 4426 (debitor) din anul financiar pana la sfarsitul lunii, fara nota de regularizare a acestei luni: exact ce
    -- regularizeaza nota de inchidere (fin.usp_ClosingEntry_Generate, Kind 1), ca sa se compare cu D300 calculat de C4.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PeriodId int, @PeriodNo tinyint, @YearStart date, @VatPeriodicity tinyint;
    SELECT @PeriodId = p.Id, @PeriodNo = p.PeriodNo, @YearStart = y.StartDate, @VatPeriodicity = y.VatPeriodicity
    FROM fin.AccountingPeriod AS p JOIN fin.FiscalYear AS y ON y.Id = p.FiscalYearId
    WHERE p.CompanyId = @CompanyId AND p.StartDate = @Start AND p.EndDate = @End;

    IF @PeriodId IS NULL OR @PeriodNo % @VatPeriodicity <> 0
    BEGIN
        SELECT CAST(0 AS bit) AS IsVatPeriodEnd, @Start AS VatFrom, CAST(0 AS decimal(19,2)) AS Collected, CAST(0 AS decimal(19,2)) AS Deductible;
        RETURN;
    END;

    DECLARE @Statutory int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);
    SELECT CAST(1 AS bit) AS IsVatPeriodEnd, DATEADD(month, 1 - @VatPeriodicity, @Start) AS VatFrom,
        CAST(ISNULL(SUM(CASE WHEN a.Code LIKE N'4427%' THEN l.CreditRon - l.DebitRon END), 0) AS decimal(19,2)) AS Collected,
        CAST(ISNULL(SUM(CASE WHEN a.Code LIKE N'4426%' THEN l.DebitRon - l.CreditRon END), 0) AS decimal(19,2)) AS Deductible
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId AND a.ChartId = @Statutory
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @End
      AND NOT EXISTS (SELECT 1 FROM fin.PeriodClosingEntry AS pc WHERE pc.EntryId = e.Id AND pc.PeriodId = @PeriodId)
      AND (a.Code LIKE N'4427%' OR a.Code LIKE N'4426%');
END;
