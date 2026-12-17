CREATE OR ALTER PROCEDURE fin.usp_PeriodClose_Check
    @CompanyId  int,
    @Code       varchar(40),
    @Start      date,
    @End        date
AS
BEGIN
    -- Un pas al listei de verificari (C3 3.3), pe set: intoarce problemele gasite (Message, DocumentRef, Amount), niciuna = pas in regula.
    -- PREV_PERIOD luna anterioara inca deschisa; EVENTS_IN_TRANSIT evenimente cu model de contare inca neprocesate de outbox (documente validate
    -- care nu au ajuns la contare); CASH_DAYS zile de casa deschise; POSTING_QUEUE coada „De contat” in luna; DRAFT_ENTRIES ciorne de note;
    -- RECONCILIATION diferentele de concordanta (fin.usp_Reconciliation_Get); BANK_STATEMENTS extrasele lunii; FX_REVALUATION reevaluarea lunii; PROFIT_TAX impozitul pe profit al anului contat (ultima luna a anului financiar); ALT_MAPPING linii nemapate in planurile cu mapare completa; ABNORMAL_BALANCES 5311 si 371 creditoare, 401 debitor pe partener.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Code = 'PREV_PERIOD'
        SELECT TOP (1) CONCAT(N'Luna care începe la ', CONVERT(char(10), StartDate, 104), N' nu e închisă.') AS Message, CAST(NULL AS nvarchar(100)) AS DocumentRef,
            CAST(NULL AS decimal(19,2)) AS Amount
        FROM fin.AccountingPeriod WHERE CompanyId = @CompanyId AND EndDate < @Start AND Status < 3 ORDER BY StartDate;
    ELSE IF @Code = 'EVENTS_IN_TRANSIT'
        SELECT CONCAT(N'Evenimentul ', m.EventType, N' din ', CONVERT(char(16), o.OccurredAt, 120), N' nu e încă tratat.') AS Message,
            CAST(o.EventId AS nvarchar(100)) AS DocumentRef, CAST(NULL AS decimal(19,2)) AS Amount
        FROM core.Outbox AS o
        JOIN fin.PostingModel AS m ON m.IsActive = 1 AND o.EventType LIKE N'%.' + m.EventType
        WHERE o.CompanyId = @CompanyId AND o.ProcessedAt IS NULL
          -- Contat deja cu „Contează acum” (nota exista) sau ajuns in coada: nu mai e in tranzit; coada are pasul ei.
          AND NOT EXISTS (SELECT 1 FROM fin.JournalEntry AS e WHERE e.SourceEventId = o.EventId)
          AND NOT EXISTS (SELECT 1 FROM fin.PostingQueue AS q WHERE q.EventId = o.EventId);
    ELSE IF @Code = 'CASH_DAYS'
        SELECT CONCAT(N'Ziua ', CONVERT(char(10), d.[Day], 104), N' a casei ', t.Code, N' nu e închisă.') AS Message, t.Code AS DocumentRef,
            CAST(NULL AS decimal(19,2)) AS Amount
        FROM fin.CashRegisterDay AS d JOIN fin.TreasuryAccount AS t ON t.Id = d.TreasuryAccountId
        WHERE t.CompanyId = @CompanyId AND d.[Day] BETWEEN @Start AND @End AND d.Status = 1;
    ELSE IF @Code = 'POSTING_QUEUE'
        SELECT CONCAT(ISNULL(q.SourceDocumentNumber, q.EventType), N' așteaptă în coada „De contat”.') AS Message, CAST(q.Id AS nvarchar(100)) AS DocumentRef,
            CAST(NULL AS decimal(19,2)) AS Amount
        FROM fin.PostingQueue AS q WHERE q.CompanyId = @CompanyId AND q.Status = 1 AND q.AccountingDate BETWEEN @Start AND @End;
    ELSE IF @Code = 'DRAFT_ENTRIES'
        SELECT CONCAT(N'Ciorna din ', CONVERT(char(10), e.AccountingDate, 104), N': ', ISNULL(e.Description, N'')) AS Message, CAST(e.Id AS nvarchar(100)) AS DocumentRef,
            e.TotalDebit AS Amount
        FROM fin.JournalEntry AS e WHERE e.CompanyId = @CompanyId AND e.Status = 1 AND e.AccountingDate BETWEEN @Start AND @End;
    ELSE IF @Code = 'RECONCILIATION'
    BEGIN
        DECLARE @Differences TABLE (Area tinyint, KeyId int, KeyName nvarchar(200), Ledger decimal(19,2), Subledger decimal(19,2), Difference decimal(19,2));
        INSERT INTO @Differences EXEC fin.usp_Reconciliation_Get @CompanyId = @CompanyId, @AsOf = @End, @Explain = 0;
        SELECT CONCAT(CASE Area WHEN 1 THEN N'Clienți' WHEN 2 THEN N'Furnizori' ELSE N'Casa' END, N' · ', ISNULL(KeyName, N'—'), N': contabil ', Ledger,
                N', evidență ', Subledger) AS Message, CAST(KeyId AS nvarchar(100)) AS DocumentRef, Difference AS Amount
        FROM @Differences;
    END
    ELSE IF @Code = 'ALT_MAPPING'
        SELECT CONCAT(N'Planul ', c.Code, N': ', COUNT(*), N' linii nemapate.') AS Message, c.Code AS DocumentRef, SUM(m.AmountRon) AS Amount
        FROM fin.JournalLineAltAccount AS m JOIN fin.ChartOfAccounts AS c ON c.Id = m.ChartId AND c.RequireCompleteMapping = 1 AND c.IsActive = 1
        WHERE m.CompanyId = @CompanyId AND m.PeriodYear = YEAR(@Start) AND m.PeriodMonth = MONTH(@Start) AND m.TargetAccountId IS NULL
        GROUP BY c.Code;
    ELSE IF @Code = 'ABNORMAL_BALANCES'
        SELECT CONCAT(N'Contul ', x.Code, CASE WHEN x.PartnerName IS NULL THEN N'' ELSE N' · ' + x.PartnerName END,
                CASE WHEN x.Net < 0 THEN N' are sold creditor.' ELSE N' are sold debitor.' END) AS Message, x.Code AS DocumentRef, ABS(x.Net) AS Amount
        FROM (
            SELECT a.Code, CASE WHEN a.Code LIKE N'401%' THEN p.Name END AS PartnerName, SUM(l.DebitRon - l.CreditRon) AS Net
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            -- Furnizorul efectiv (N5.6, SP-24): factura celui unit si plata celui pastrat se compenseaza.
            LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = l.PartnerId
            LEFT JOIN core.Partner AS p ON p.Id = COALESCE(pe.EffectivePartnerId, l.PartnerId)
            WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate <= @End
              AND e.AccountingDate >= ISNULL((SELECT y.StartDate FROM fin.FiscalYear AS y WHERE y.CompanyId = @CompanyId AND y.StartDate <= @End AND y.EndDate >= @End),
                                             DATEFROMPARTS(YEAR(@End), 1, 1))
              AND (a.Code LIKE N'5311%' OR a.Code LIKE N'371%' OR a.Code LIKE N'401%')
            GROUP BY a.Code, CASE WHEN a.Code LIKE N'401%' THEN p.Name END, CASE WHEN a.Code LIKE N'401%' THEN p.Id END) AS x
        WHERE (x.Code LIKE N'401%' AND x.Net > 0) OR (x.Code NOT LIKE N'401%' AND x.Net < 0);
    ELSE IF @Code = 'BANK_STATEMENTS'
        -- Conturile bancare active cu extrase importate (F2 3.3; Fin 1.25): extrasele ajung pana la sfarsitul lunii, niciun gol neacceptat in luna,
        -- liniile datate in luna validate. Conturile fara niciun extras (banca nu se importa) nu intra.
        SELECT x.Message, x.DocumentRef, x.Amount
        FROM (
            SELECT CONCAT(N'Extrasele contului ', t.Code, N' se opresc la ', CONVERT(char(10), s.LastTo, 104), N'.') AS Message, t.Code AS DocumentRef,
                CAST(NULL AS decimal(19,2)) AS Amount
            FROM fin.TreasuryAccount AS t
            CROSS APPLY (SELECT MAX(b.PeriodTo) AS LastTo FROM fin.BankStatement AS b WHERE b.TreasuryAccountId = t.Id) AS s
            WHERE t.CompanyId = @CompanyId AND t.Kind = 1 AND t.IsActive = 1 AND s.LastTo < @End
            UNION ALL
            SELECT CONCAT(N'Extrasul ', ISNULL(b.StatementNo, CONVERT(char(10), b.StatementDate, 104)), N' al contului ', t.Code, N' are un gol față de extrasul anterior.'),
                t.Code, CAST(NULL AS decimal(19,2))
            FROM fin.BankStatement AS b JOIN fin.TreasuryAccount AS t ON t.Id = b.TreasuryAccountId
            WHERE b.CompanyId = @CompanyId AND b.ContinuityStatus = 2 AND b.PeriodFrom <= @End AND b.PeriodTo >= @Start
            UNION ALL
            SELECT CONCAT(N'Contul ', t.Code, N': ', COUNT(*), N' linii de extras din lună nevalidate.'), t.Code, SUM(ABS(l.Amount))
            FROM fin.BankStatementLine AS l JOIN fin.TreasuryAccount AS t ON t.Id = l.TreasuryAccountId
            WHERE t.CompanyId = @CompanyId AND l.BookingDate BETWEEN @Start AND @End AND l.MatchStatus <> 4
            GROUP BY t.Code) AS x;
    ELSE IF @Code = 'FX_REVALUATION'
        -- Reevaluarea valutara a lunii validata (F4; Fin 1.25), doar daca firma are la sfarsitul lunii solduri in valuta pe conturile de bilant
        -- (clasele 1-5 ale planului romanesc, din liniile cu valuta ale anului financiar).
        SELECT N'Reevaluarea valutară a lunii nu e validată.' AS Message, CONCAT(YEAR(@End), N'-', RIGHT(N'0' + CAST(MONTH(@End) AS nvarchar(2)), 2)) AS DocumentRef,
            CAST(NULL AS decimal(19,2)) AS Amount
        WHERE NOT EXISTS (SELECT 1 FROM fin.FxRevaluationRun AS r WHERE r.CompanyId = @CompanyId AND r.PeriodYear = YEAR(@End) AND r.PeriodMonth = MONTH(@End) AND r.Status = 2)
          AND EXISTS (
            SELECT 1
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            JOIN fin.ChartOfAccounts AS c ON c.Id = a.ChartId AND c.Kind = 1
            WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate <= @End AND l.CurrencyCode IS NOT NULL AND l.CurrencyCode <> 'RON'
              AND e.AccountingDate >= ISNULL((SELECT y.StartDate FROM fin.FiscalYear AS y WHERE y.CompanyId = @CompanyId AND y.StartDate <= @End AND y.EndDate >= @End),
                                             DATEFROMPARTS(YEAR(@End), 1, 1))
              AND LEFT(a.Code, 1) BETWEEN '1' AND '5'
            GROUP BY a.Id, l.CurrencyCode
            HAVING SUM(CASE WHEN l.Side = 1 THEN l.AmountCurrency ELSE -l.AmountCurrency END) <> 0);
    ELSE IF @Code = 'PROFIT_TAX'
        -- Impozitul pe profit (sau pe veniturile microintreprinderii) al anului contat inainte de inchiderea ultimei luni a anului financiar
        -- (C3 3.6 pasul 1; Fin 1.27): calculul trimestrului 4 (C4.6) are nota validata, cu suma contata egala cu impozitul calculat.
        SELECT x.Message, CONCAT(YEAR(@End), N'-T4') AS DocumentRef, x.Amount
        FROM (SELECT CASE WHEN c.Id IS NULL THEN N'Impozitul pe profit al anului nu e calculat (trimestrul 4).'
                          WHEN c.EntryId IS NULL OR e.Status IS NULL OR e.Status <> 2 THEN N'Impozitul pe profit al anului e calculat, dar nu e contat.'
                          WHEN c.PostedAmount <> c.TaxDue THEN N'Impozitul pe profit a fost recalculat după contare; contați din nou.' END AS Message,
                     c.TaxDue AS Amount
              FROM (SELECT 1 AS One) AS d
              LEFT JOIN fin.ProfitTaxComputation AS c ON c.CompanyId = @CompanyId AND c.[Year] = YEAR(@End) AND c.Quarter = 4
              LEFT JOIN fin.JournalEntry AS e ON e.Id = c.EntryId
              WHERE EXISTS (SELECT 1 FROM fin.FiscalYear AS y WHERE y.CompanyId = @CompanyId AND y.EndDate = @End)) AS x
        WHERE x.Message IS NOT NULL;
    ELSE
        THROW 51903, N'Pasul listei de verificări nu există.', 1;
END;
