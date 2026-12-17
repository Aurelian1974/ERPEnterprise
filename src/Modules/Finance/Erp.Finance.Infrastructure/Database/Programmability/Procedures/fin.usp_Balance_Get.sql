CREATE OR ALTER PROCEDURE fin.usp_Balance_Get
    @CompanyId       int,
    @ChartId         int = NULL,
    @From            date,
    @To              date,
    @IncludeClosing  bit = 1,
    @AccountFilter   nvarchar(20) = NULL,
    @ByPartner       bit = 0,
    @ByCostCenter    bit = 0,
    @ByProject       bit = 0
AS
BEGIN
    -- Balanta de verificare pe cerere (C5 3.2), pe set, la nivel de cont frunza: anul financiar al perioadei (o perioada nu trece peste doi ani,
    -- 51973), apoi pe cont (si pe partener, centru de cost, proiect, la cerere) soldurile initiale ale anului (notele de deschidere, SourceKind 5, din prima zi a anului; rulajele importate la punerea in functiune sunt tot note de deschidere,
    -- datate mai tarziu, deci intra la rulaje precedente),
    -- rulajele precedente (de la inceputul anului pana inainte de @From) si rulajele perioadei, din notele validate (si cele stornate: storno-ul
    -- are nota lui). Notele de inchidere (SourceKind 4, fara nota impozitului pe profit, care e o cheltuiala a perioadei) se pot exclude (C5 regula 3). Planul romanesc citeste liniile; un plan alternativ citeste
    -- maparea (C1 3.6), cu „Nemapat” pe cont NULL. La sfarsit, conturile planului (cod, denumire, tip), pentru nivelurile sintetice.
    -- Defalcarea pe partener e pe cel efectiv (N5.6, SP-24).
    -- Planul romanesc citeste lunile intregi inchise din soldurile materializate (fin.AccountPeriodBalance, C5 3.1) si restul din linii; planul
    -- alternativ citeste vederea indexata a lunilor intregi si liniile pentru restul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @YearStart date, @YearEnd date;
    SELECT @YearStart = StartDate, @YearEnd = EndDate FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND StartDate <= @From AND EndDate >= @From;
    IF @YearStart IS NULL
        SELECT @YearStart = DATEFROMPARTS(YEAR(@From), 1, 1), @YearEnd = DATEFROMPARTS(YEAR(@From), 12, 31);
    IF @To < @From OR @To > @YearEnd
        THROW 51973, N'Balanța e pe un singur an financiar: intervalul trece în anul următor.', 1;

    DECLARE @Statutory int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);
    SET @ChartId = ISNULL(@ChartId, @Statutory);

    SELECT @YearStart AS YearStart, @YearEnd AS YearEnd, CAST(CASE WHEN @ChartId = @Statutory THEN 0 ELSE 1 END AS bit) AS IsAlternative;

    IF @ChartId = @Statutory
    BEGIN
        -- Lunile intregi inchise, cu soldurile materializate (C5 3.1; Fin 1.26) construite dupa ultima nota a lunii, se citesc din
        -- fin.AccountPeriodBalance; restul (lunile deschise, cele taiate de @From sau @To, cele construite inainte de o nota scrisa sau rescrisa
        -- dupa aceea, de pilda nota de deschidere la inchiderea anului) din linii. Luna e cheia An * 12 + Luna.
        DECLARE @StatFromKey int = YEAR(@From) * 12 + MONTH(@From);
        DECLARE @Built TABLE (MonthKey int PRIMARY KEY);
        INSERT INTO @Built (MonthKey)
        SELECT YEAR(p.StartDate) * 12 + MONTH(p.StartDate)
        FROM fin.AccountingPeriod AS p
        WHERE p.CompanyId = @CompanyId AND p.Status >= 3 AND p.BalancesBuiltAt IS NOT NULL AND p.StartDate >= @YearStart AND p.EndDate <= @To
          AND DAY(p.StartDate) = 1 AND p.EndDate = EOMONTH(p.StartDate) AND (p.StartDate >= @From OR p.EndDate < @From)
          AND NOT EXISTS (SELECT 1 FROM fin.JournalEntry AS e WHERE e.CompanyId = @CompanyId AND e.AccountingDate BETWEEN p.StartDate AND p.EndDate
                          AND (e.CreatedAt > p.BalancesBuiltAt OR e.ModifiedAt > p.BalancesBuiltAt OR e.ValidatedAt > p.BalancesBuiltAt));

        SELECT x.AccountCode, COALESCE(pe.EffectivePartnerId, x.PartnerId) AS PartnerId, x.CostCenterId, x.ProjectId, SUM(x.OpeningDebit) AS OpeningDebit, SUM(x.OpeningCredit) AS OpeningCredit,
            SUM(x.PriorDebit) AS PriorDebit, SUM(x.PriorCredit) AS PriorCredit, SUM(x.PeriodDebit) AS PeriodDebit, SUM(x.PeriodCredit) AS PeriodCredit
        FROM (
            SELECT a.Code AS AccountCode,
                CASE WHEN @ByPartner = 1 THEN b.PartnerId END AS PartnerId, CASE WHEN @ByCostCenter = 1 THEN b.CostCenterId END AS CostCenterId,
                CASE WHEN @ByProject = 1 THEN b.ProjectId END AS ProjectId,
                b.OpeningDebitRon AS OpeningDebit, b.OpeningCreditRon AS OpeningCredit,
                CASE WHEN k.MonthKey < @StatFromKey THEN v.Debit ELSE 0 END AS PriorDebit, CASE WHEN k.MonthKey < @StatFromKey THEN v.Credit ELSE 0 END AS PriorCredit,
                CASE WHEN k.MonthKey >= @StatFromKey THEN v.Debit ELSE 0 END AS PeriodDebit, CASE WHEN k.MonthKey >= @StatFromKey THEN v.Credit ELSE 0 END AS PeriodCredit
            FROM fin.AccountPeriodBalance AS b
            JOIN @Built AS k ON k.MonthKey = b.PeriodYear * 12 + b.PeriodMonth
            JOIN fin.GlAccount AS a ON a.Id = b.AccountId
            CROSS APPLY (SELECT b.DebitRon + CASE WHEN @IncludeClosing = 1 THEN b.ClosingDebitRon ELSE 0 END AS Debit,
                                b.CreditRon + CASE WHEN @IncludeClosing = 1 THEN b.ClosingCreditRon ELSE 0 END AS Credit) AS v
            WHERE b.CompanyId = @CompanyId AND b.ChartId = @Statutory AND b.PeriodYear BETWEEN YEAR(@YearStart) AND YEAR(@To)
              AND (@AccountFilter IS NULL OR a.Code LIKE @AccountFilter + N'%')
            UNION ALL
            SELECT a.Code,
                CASE WHEN @ByPartner = 1 THEN l.PartnerId END, CASE WHEN @ByCostCenter = 1 THEN l.CostCenterId END,
                CASE WHEN @ByProject = 1 THEN l.ProjectId END,
                CASE WHEN (e.SourceKind = 5 AND e.AccountingDate = @YearStart) THEN l.DebitRon ELSE 0 END,
                CASE WHEN (e.SourceKind = 5 AND e.AccountingDate = @YearStart) THEN l.CreditRon ELSE 0 END,
                CASE WHEN NOT (e.SourceKind = 5 AND e.AccountingDate = @YearStart) AND e.AccountingDate < @From THEN l.DebitRon ELSE 0 END,
                CASE WHEN NOT (e.SourceKind = 5 AND e.AccountingDate = @YearStart) AND e.AccountingDate < @From THEN l.CreditRon ELSE 0 END,
                CASE WHEN NOT (e.SourceKind = 5 AND e.AccountingDate = @YearStart) AND e.AccountingDate >= @From THEN l.DebitRon ELSE 0 END,
                CASE WHEN NOT (e.SourceKind = 5 AND e.AccountingDate = @YearStart) AND e.AccountingDate >= @From THEN l.CreditRon ELSE 0 END
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @To
              AND (@IncludeClosing = 1 OR e.SourceKind <> 4 OR e.SourceDocumentType = 'Finance.ProfitTax')
              AND (@AccountFilter IS NULL OR a.Code LIKE @AccountFilter + N'%')
              AND NOT EXISTS (SELECT 1 FROM @Built AS k WHERE k.MonthKey = YEAR(e.AccountingDate) * 12 + MONTH(e.AccountingDate))
        ) AS x
        LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = x.PartnerId
        GROUP BY x.AccountCode, COALESCE(pe.EffectivePartnerId, x.PartnerId), x.CostCenterId, x.ProjectId;
    END
    ELSE
    BEGIN
        -- Plan alternativ: lunile intregi de dupa prima luna a anului citesc vederea indexata fin.v_AltAccountMonth (C1 7), restul (prima luna,
        -- cu notele de deschidere, si lunile taiate de @From sau @To) liniile maparii. Cu defalcare pe partener, centru de cost sau proiect,
        -- totul din linii (vederea nu are dimensiunile). Luna e cheia An * 12 + Luna.
        DECLARE @FromKey int = YEAR(@From) * 12 + MONTH(@From);
        DECLARE @ViewFrom int = YEAR(@YearStart) * 12 + MONTH(@YearStart) + 1,
            @ViewTo int = YEAR(@To) * 12 + MONTH(@To) - CASE WHEN @To = EOMONTH(@To) THEN 0 ELSE 1 END,
            @SkipKey int = CASE WHEN DAY(@From) = 1 THEN -1 ELSE @FromKey END;
        IF @ByPartner = 1 OR @ByCostCenter = 1 OR @ByProject = 1
            SET @ViewTo = @ViewFrom - 1;

        SELECT x.AccountCode, COALESCE(pe.EffectivePartnerId, x.PartnerId) AS PartnerId, x.CostCenterId, x.ProjectId, SUM(x.OpeningDebit) AS OpeningDebit, SUM(x.OpeningCredit) AS OpeningCredit,
            SUM(x.PriorDebit) AS PriorDebit, SUM(x.PriorCredit) AS PriorCredit, SUM(x.PeriodDebit) AS PeriodDebit, SUM(x.PeriodCredit) AS PeriodCredit
        FROM (
            SELECT t.Code AS AccountCode, CAST(NULL AS int) AS PartnerId, CAST(NULL AS int) AS CostCenterId, CAST(NULL AS int) AS ProjectId,
                CAST(0 AS decimal(19,2)) AS OpeningDebit, CAST(0 AS decimal(19,2)) AS OpeningCredit,
                CASE WHEN v.PeriodYear * 12 + v.PeriodMonth < @FromKey THEN v.DebitRon ELSE 0 END AS PriorDebit,
                CASE WHEN v.PeriodYear * 12 + v.PeriodMonth < @FromKey THEN v.CreditRon ELSE 0 END AS PriorCredit,
                CASE WHEN v.PeriodYear * 12 + v.PeriodMonth >= @FromKey THEN v.DebitRon ELSE 0 END AS PeriodDebit,
                CASE WHEN v.PeriodYear * 12 + v.PeriodMonth >= @FromKey THEN v.CreditRon ELSE 0 END AS PeriodCredit
            FROM fin.v_AltAccountMonth AS v WITH (NOEXPAND)
            LEFT JOIN fin.GlAccount AS t ON t.Id = v.TargetAccountId
            WHERE v.ChartId = @ChartId AND v.CompanyId = @CompanyId AND v.PeriodYear BETWEEN (@ViewFrom - 1) / 12 AND @ViewTo / 12
              AND v.PeriodYear * 12 + v.PeriodMonth BETWEEN @ViewFrom AND @ViewTo AND v.PeriodYear * 12 + v.PeriodMonth <> @SkipKey
              AND (@IncludeClosing = 1 OR v.SourceKind <> 4 OR v.SourceDocumentType = 'Finance.ProfitTax') AND (@AccountFilter IS NULL OR t.Code LIKE @AccountFilter + N'%')
            UNION ALL
            SELECT t.Code,
                CASE WHEN @ByPartner = 1 THEN l.PartnerId END, CASE WHEN @ByCostCenter = 1 THEN l.CostCenterId END,
                CASE WHEN @ByProject = 1 THEN l.ProjectId END,
                CASE WHEN (e.SourceKind = 5 AND e.AccountingDate = @YearStart) AND m.Side = 1 THEN m.AmountRon ELSE 0 END,
                CASE WHEN (e.SourceKind = 5 AND e.AccountingDate = @YearStart) AND m.Side = 2 THEN m.AmountRon ELSE 0 END,
                CASE WHEN NOT (e.SourceKind = 5 AND e.AccountingDate = @YearStart) AND e.AccountingDate < @From AND m.Side = 1 THEN m.AmountRon ELSE 0 END,
                CASE WHEN NOT (e.SourceKind = 5 AND e.AccountingDate = @YearStart) AND e.AccountingDate < @From AND m.Side = 2 THEN m.AmountRon ELSE 0 END,
                CASE WHEN NOT (e.SourceKind = 5 AND e.AccountingDate = @YearStart) AND e.AccountingDate >= @From AND m.Side = 1 THEN m.AmountRon ELSE 0 END,
                CASE WHEN NOT (e.SourceKind = 5 AND e.AccountingDate = @YearStart) AND e.AccountingDate >= @From AND m.Side = 2 THEN m.AmountRon ELSE 0 END
            FROM fin.JournalLineAltAccount AS m
            JOIN fin.JournalLine AS l ON l.Id = m.JournalLineId
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            LEFT JOIN fin.GlAccount AS t ON t.Id = m.TargetAccountId
            WHERE m.ChartId = @ChartId AND m.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @To
              AND NOT (m.PeriodYear * 12 + m.PeriodMonth BETWEEN @ViewFrom AND @ViewTo AND m.PeriodYear * 12 + m.PeriodMonth <> @SkipKey)
              AND (@IncludeClosing = 1 OR e.SourceKind <> 4 OR e.SourceDocumentType = 'Finance.ProfitTax') AND (@AccountFilter IS NULL OR t.Code LIKE @AccountFilter + N'%')
        ) AS x
        LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = x.PartnerId
        GROUP BY x.AccountCode, COALESCE(pe.EffectivePartnerId, x.PartnerId), x.CostCenterId, x.ProjectId;
    END;

    SELECT Code, Name, AccountType FROM fin.GlAccount WHERE ChartId = @ChartId;
END;
