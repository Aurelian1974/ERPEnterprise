CREATE OR ALTER PROCEDURE fin.usp_Balance_Currency
    @CompanyId      int,
    @From           date,
    @To             date,
    @AccountFilter  nvarchar(20) = NULL
AS
BEGIN
    -- Balanta in valuta (C5 3.2, macheta c5-01; Fin 1.24): pe cont si valuta, din liniile validate cu valuta ale planului romanesc, in acelasi an
    -- financiar ca balanta de verificare (51973 cand intervalul trece in anul urmator). Soldul initial cuprinde notele de deschidere si rulajele
    -- dinaintea perioadei; sumele in valuta si echivalentul lor in lei, cu semnul debit − credit pentru solduri.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @YearStart date, @YearEnd date;
    SELECT @YearStart = StartDate, @YearEnd = EndDate FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND StartDate <= @From AND EndDate >= @From;
    IF @YearStart IS NULL
        SELECT @YearStart = DATEFROMPARTS(YEAR(@From), 1, 1), @YearEnd = DATEFROMPARTS(YEAR(@From), 12, 31);
    IF @To < @From OR @To > @YearEnd
        THROW 51973, N'Balanța e pe un singur an financiar: intervalul trece în anul următor.', 1;

    SELECT a.Code AS AccountCode, a.Name AS AccountName, l.CurrencyCode,
        SUM(CASE WHEN e.AccountingDate < @From THEN CASE WHEN l.Side = 1 THEN l.AmountCurrency ELSE -l.AmountCurrency END ELSE 0 END) AS OpeningCurrency,
        SUM(CASE WHEN e.AccountingDate < @From THEN l.DebitRon - l.CreditRon ELSE 0 END) AS OpeningRon,
        SUM(CASE WHEN e.AccountingDate >= @From AND l.Side = 1 THEN l.AmountCurrency ELSE 0 END) AS DebitCurrency,
        SUM(CASE WHEN e.AccountingDate >= @From AND l.Side = 2 THEN l.AmountCurrency ELSE 0 END) AS CreditCurrency,
        SUM(CASE WHEN e.AccountingDate >= @From THEN l.DebitRon ELSE 0 END) AS DebitRon,
        SUM(CASE WHEN e.AccountingDate >= @From THEN l.CreditRon ELSE 0 END) AS CreditRon
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @To AND l.CurrencyCode IS NOT NULL AND l.CurrencyCode <> 'RON'
      AND (@AccountFilter IS NULL OR a.Code LIKE @AccountFilter + N'%')
    GROUP BY a.Code, a.Name, l.CurrencyCode
    ORDER BY a.Code, l.CurrencyCode;
END;
