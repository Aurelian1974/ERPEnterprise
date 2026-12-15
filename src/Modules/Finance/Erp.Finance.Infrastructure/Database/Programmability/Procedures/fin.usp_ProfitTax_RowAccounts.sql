CREATE OR ALTER PROCEDURE fin.usp_ProfitTax_RowAccounts
    @CompanyId  int,
    @Year       smallint,
    @Quarter    tinyint,
    @RowCode    varchar(30)
AS
BEGIN
    -- Detalierea unui rand al fisei (C4.6b) pe conturile care au contribuit, cumulat de la inceputul anului pana la sfarsitul trimestrului, cu
    -- aceleasi excluderi ca fin.usp_ProfitTax_Data: veniturile (7), cheltuielile (6), nedeductibilele (tratamentele 2 si 6), protocolul (3),
    -- cheltuielile sociale (5), veniturile neimpozabile (7 cu tratamentul 4), sponsorizarile (6) si bazele limitelor (641 salariile, 70 cifra de
    -- afaceri). Suma este in sensul randului (veniturile cu semn schimbat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @YearStart date = (SELECT StartDate FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND Year = @Year);
    IF @YearStart IS NULL
        THROW 51901, N'Anul financiar nu există.', 1;
    DECLARE @QuarterEnd date = EOMONTH(DATEADD(MONTH, 3 * @Quarter - 1, @YearStart));
    DECLARE @Statutory int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

    SELECT a.Code AS AccountCode, a.Name AS AccountName, a.TaxTreatment,
        CAST(SUM(CASE WHEN LEFT(a.Code, 1) = N'7' THEN l.CreditRon - l.DebitRon ELSE l.DebitRon - l.CreditRon END) AS decimal(19,2)) AS Amount
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId AND a.ChartId = @Statutory
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @QuarterEnd
      AND LEFT(a.Code, 1) IN (N'6', N'7') AND a.Code NOT LIKE N'691%' AND a.Code NOT LIKE N'698%'
      AND NOT EXISTS (SELECT 1 FROM fin.PeriodClosingEntry AS pc WHERE pc.EntryId = e.Id AND pc.Kind = 2)
      AND (   (@RowCode = 'REVENUES' AND LEFT(a.Code, 1) = N'7')
           OR (@RowCode = 'EXPENSES' AND LEFT(a.Code, 1) = N'6')
           OR (@RowCode = 'NON_DEDUCTIBLE' AND LEFT(a.Code, 1) = N'6' AND a.TaxTreatment IN (2, 6))
           OR (@RowCode = 'PROTOCOL_OVER' AND LEFT(a.Code, 1) = N'6' AND a.TaxTreatment = 3)
           OR (@RowCode = 'SOCIAL_OVER' AND ((LEFT(a.Code, 1) = N'6' AND a.TaxTreatment = 5) OR a.Code LIKE N'641%'))
           OR (@RowCode = 'NON_TAXABLE' AND LEFT(a.Code, 1) = N'7' AND a.TaxTreatment = 4)
           OR (@RowCode = 'SPONSORSHIP' AND ((LEFT(a.Code, 1) = N'6' AND a.TaxTreatment = 6) OR a.Code LIKE N'70%')))
    GROUP BY a.Code, a.Name, a.TaxTreatment
    HAVING SUM(l.DebitRon - l.CreditRon) <> 0
    ORDER BY a.Code;
END;
