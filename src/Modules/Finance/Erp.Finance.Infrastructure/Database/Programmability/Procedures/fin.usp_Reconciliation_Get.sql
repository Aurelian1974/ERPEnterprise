CREATE OR ALTER PROCEDURE fin.usp_Reconciliation_Get
    @CompanyId  int,
    @AsOf       date,
    @Explain    bit = 1
AS
BEGIN
    -- Concordantele la o data (C3 3.4): soldul contabil (D − C, din anul financiar al datei) fata de evidenta operativa, pe zona si cheie.
    -- Clienti: conturile rolurilor CustomerReceivable si CustomerAdvance (cu analiticele lor) pe partener, fata de partidele clientilor la data
    -- (F3); furnizori: SupplierPayable si SupplierAdvance fata de partidele furnizorilor; casa: contul fiecarei case in lei fata de soldul
    -- ultimei zile din registrul de casa; bancile (6) fata de ultimul extras, avansurile 542 (7) pe angajat, TVA neexigibila 4428 (8) pe partener
    -- (Fin 1.25). Intai randurile cu diferenta, apoi documentele din coada „De contat” care le explica (documentul
    -- partidei e in coada), doar cu @Explain = 1 (lista de verificari citeste doar diferentele). Zonele pe partener
    -- aduna pe partenerul efectiv (N5.6, SP-24): nota facturii e pe cel unit, iar a platii pe cel pastrat.
    -- Partidele se iau dupa data contabila, ca notele lor (R162): o factura de furnizor din octombrie inregistrata in noiembrie nu e o diferenta a lui octombrie;
    -- alocarea ei se numara de cand sunt inregistrate ambele partide. Diferenta de curs a alocarii se conteaza insa la data alocarii, pe contul
    -- partenerului: cat timp alocarea nu se numara, evidenta operativa ia diferenta contata (cu stornarile ei) pe langa partide.
    -- Cifrele (SP-29): zonele (Area) 1 = clienti, 2 = furnizori (ca OpenItem.Role), 3 = casa, 6 = banci, 7 = avansuri spre decontare, 8 = TVA neexigibil;
    -- ChartOfAccounts.Kind 1 = planul statutar; JournalEntry.Status 1 = ciorna, 2 = validata, 3 = stornata (deci >= 2 = contata); JournalLine.Side 1 = debit;
    -- Allocation.Status 1 = activa; TreasuryAccount.Kind 1 = cont bancar, 2 = casa; CashDocument.Status 2 = validat, 3 = stornat; ExpenseReport.Status 4 = validat;
    -- PostingQueue.Status 1 = in asteptare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Suma x curs: operanzii adusi la decimal(19,2) si decimal(18,8), ca produsul sa ajunga intreg (10 zecimale) la core.fn_RoundMagnitude.

    DECLARE @YearStart date = ISNULL((SELECT StartDate FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND StartDate <= @AsOf AND EndDate >= @AsOf),
        DATEFROMPARTS(YEAR(@AsOf), 1, 1));
    DECLARE @Statutory int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

    DECLARE @RoleCodes TABLE (Area tinyint, Code nvarchar(20));
    INSERT INTO @RoleCodes
    SELECT DISTINCT CASE WHEN r.Role IN ('CustomerReceivable', 'CustomerAdvance') THEN 1 ELSE 2 END, a.Code
    FROM fin.GlAccountRoleAssignment AS r JOIN fin.GlAccount AS a ON a.Id = r.AccountId
    WHERE r.Role IN ('CustomerReceivable', 'CustomerAdvance', 'SupplierPayable', 'SupplierAdvance') AND (r.CompanyId IS NULL OR r.CompanyId = @CompanyId)
      AND r.ValidFrom <= @AsOf AND (r.ValidTo IS NULL OR r.ValidTo >= @AsOf);

    DECLARE @Ledger TABLE (Area tinyint, PartnerId int, Amount decimal(19,2));
    INSERT INTO @Ledger
    SELECT rc.Area, COALESCE(pe.EffectivePartnerId, l.PartnerId), SUM(l.DebitRon - l.CreditRon)
    FROM fin.JournalLine AS l
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = l.PartnerId
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId AND a.ChartId = @Statutory
    CROSS APPLY (SELECT TOP (1) c.Area FROM @RoleCodes AS c
                 WHERE a.Code = c.Code OR a.Code LIKE c.Code + N'.%' OR (CHARINDEX(N'.', c.Code) = 0 AND a.Code LIKE c.Code + N'[0-9]%')) AS rc
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @AsOf
    GROUP BY rc.Area, COALESCE(pe.EffectivePartnerId, l.PartnerId);

    DECLARE @Sub TABLE (Area tinyint, PartnerId int, Amount decimal(19,2));
    INSERT INTO @Sub
    SELECT u.Role, COALESCE(pe.EffectivePartnerId, u.PartnerId), SUM(u.Ron)
    FROM (SELECT o.Role, o.PartnerId, v.OpenRon AS Ron
          FROM fin.OpenItem AS o
          OUTER APPLY (SELECT SUM(a.DebitAmount) AS Allocated FROM fin.Allocation AS a JOIN fin.OpenItem AS k ON k.Id = a.CreditOpenItemId
                       WHERE a.DebitOpenItemId = o.Id AND a.AllocationDate <= @AsOf AND k.AccountingDate <= @AsOf AND (a.Status = 1 OR CAST(a.UndoneAt AS date) > @AsOf)) AS d
          OUTER APPLY (SELECT SUM(a.CreditAmount) AS Allocated FROM fin.Allocation AS a JOIN fin.OpenItem AS k ON k.Id = a.DebitOpenItemId
                       WHERE a.CreditOpenItemId = o.Id AND a.AllocationDate <= @AsOf AND k.AccountingDate <= @AsOf AND (a.Status = 1 OR CAST(a.UndoneAt AS date) > @AsOf)) AS c
          CROSS APPLY (SELECT o.Amount - ISNULL(d.Allocated, 0) + ISNULL(c.Allocated, 0) AS OpenAsOf) AS x
          CROSS APPLY (SELECT CAST(rnd.Amount AS decimal(19,2)) AS OpenRon FROM core.fn_RoundMagnitude(CAST(x.OpenAsOf AS decimal(19,2)) * CAST(o.ExchangeRate AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd) AS v
          WHERE o.CompanyId = @CompanyId AND o.AccountingDate <= @AsOf AND o.Role IN (1, 2)
          UNION ALL
          SELECT x.Role, x.PartnerId, x.DifferenceRon
          FROM fin.FxDifference AS x
          JOIN fin.Allocation AS a ON a.Id = x.AllocationId
          JOIN fin.OpenItem AS d ON d.Id = a.DebitOpenItemId
          JOIN fin.OpenItem AS c ON c.Id = a.CreditOpenItemId
          WHERE x.CompanyId = @CompanyId AND x.DifferenceDate <= @AsOf AND (d.AccountingDate > @AsOf OR c.AccountingDate > @AsOf)) AS u
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = u.PartnerId
    GROUP BY u.Role, COALESCE(pe.EffectivePartnerId, u.PartnerId);

    DECLARE @Rows TABLE (Area tinyint, KeyId int, KeyName nvarchar(200), Ledger decimal(19,2), Subledger decimal(19,2));
    INSERT INTO @Rows
    SELECT ISNULL(g.Area, s.Area), ISNULL(g.PartnerId, s.PartnerId), p.Name, ISNULL(g.Amount, 0), ISNULL(s.Amount, 0)
    FROM @Ledger AS g
    FULL JOIN @Sub AS s ON s.Area = g.Area AND s.PartnerId = g.PartnerId
    LEFT JOIN core.Partner AS p ON p.Id = ISNULL(g.PartnerId, s.PartnerId)
    WHERE ISNULL(g.Amount, 0) <> ISNULL(s.Amount, 0);

    INSERT INTO @Rows
    SELECT 3, t.Id, t.Code + N' · ' + t.Name, ISNULL(gl.Amount, 0), ISNULL(cd.Closing, 0)
    FROM fin.TreasuryAccount AS t
    OUTER APPLY (SELECT TOP (1) d.ClosingBalance AS Closing FROM fin.CashRegisterDay AS d WHERE d.TreasuryAccountId = t.Id AND d.[Day] <= @AsOf ORDER BY d.[Day] DESC) AS cd
    OUTER APPLY (SELECT SUM(l.DebitRon - l.CreditRon) AS Amount
                 FROM fin.JournalLine AS l
                 JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
                 JOIN fin.GlAccount AS a ON a.Id = l.AccountId AND a.ChartId = @Statutory
                 WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @AsOf
                   AND (a.Code = t.GlAccountCode OR a.Code LIKE t.GlAccountCode + N'.%')) AS gl
    WHERE t.CompanyId = @CompanyId AND t.Kind = 2 AND t.CurrencyCode = 'RON' AND t.GlAccountCode IS NOT NULL AND ISNULL(gl.Amount, 0) <> ISNULL(cd.Closing, 0);

    -- Bancile (zona 6): contul fiecarui cont bancar fata de soldul final al ultimului extras pana la data; in lei pe conturile in lei, in valuta
    -- (suma in valuta a liniilor contului) pe cele in valuta. Conturile fara extras nu intra.
    INSERT INTO @Rows
    SELECT 6, t.Id, CONCAT(t.Code, N' · ', t.Name, CASE WHEN t.CurrencyCode = 'RON' THEN N'' ELSE N' (' + t.CurrencyCode + N')' END), x.Amount, st.Closing
    FROM fin.TreasuryAccount AS t
    CROSS APPLY (SELECT TOP (1) b.ClosingBalance AS Closing FROM fin.BankStatement AS b
                 WHERE b.TreasuryAccountId = t.Id AND b.PeriodTo <= @AsOf ORDER BY b.PeriodTo DESC, b.StatementDate DESC, b.Id DESC) AS st
    OUTER APPLY (SELECT SUM(l.DebitRon - l.CreditRon) AS Ron,
                        SUM(CASE WHEN l.Side = 1 THEN l.AmountCurrency ELSE -l.AmountCurrency END) AS InCurrency
                 FROM fin.JournalLine AS l
                 JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
                 JOIN fin.GlAccount AS a ON a.Id = l.AccountId AND a.ChartId = @Statutory
                 WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @AsOf
                   AND (a.Code = t.GlAccountCode OR a.Code LIKE t.GlAccountCode + N'.%')
                   AND (t.CurrencyCode = 'RON' OR l.CurrencyCode = t.CurrencyCode)) AS gl
    CROSS APPLY (SELECT ISNULL(CASE WHEN t.CurrencyCode = 'RON' THEN gl.Ron ELSE gl.InCurrency END, 0) AS Amount) AS x
    WHERE t.CompanyId = @CompanyId AND t.Kind = 1 AND t.GlAccountCode IS NOT NULL AND x.Amount <> st.Closing;

    -- Avansurile spre decontare (zona 7, contul 542 si analiticele lui, pe angajat, in lei): avansurile platite, restituirile si diferentele platite
    -- din documentele de casa (validate sau stornate, cu storno-ul lor), minus deconturile validate in lei, de la inceput pana la data (soldul
    -- contabil vine in anul nou prin notele de deschidere).
    DECLARE @Advances TABLE (EmployeeId int PRIMARY KEY, Amount decimal(19,2));
    INSERT INTO @Advances
    SELECT x.EmployeeId, SUM(x.Amount)
    FROM (
        SELECT d.EmployeeId, CASE WHEN t.Code = N'INC-RESTITUIRE-AVANS' THEN -l.AmountRon ELSE l.AmountRon END AS Amount
        FROM fin.CashDocumentLine AS l
        JOIN fin.CashDocument AS d ON d.Id = l.CashDocumentId
        JOIN fin.TreasuryOperationType AS t ON t.Id = l.TreasuryOperationTypeId
        WHERE d.CompanyId = @CompanyId AND d.Status IN (2, 3) AND d.DocumentDate <= @AsOf AND d.EmployeeId IS NOT NULL
          AND t.Code IN (N'PLATA-AVANS-DECONTARE', N'INC-RESTITUIRE-AVANS', N'PLATA-DIFERENTA-DECONT')
        UNION ALL
        SELECT r.EmployeeId, -r.TotalJustified
        FROM fin.ExpenseReport AS r
        WHERE r.CompanyId = @CompanyId AND r.Status = 4 AND r.CurrencyCode = 'RON' AND r.DocumentDate <= @AsOf) AS x
    GROUP BY x.EmployeeId;

    DECLARE @Ledger542 TABLE (EmployeeId int PRIMARY KEY, Amount decimal(19,2));
    INSERT INTO @Ledger542
    SELECT ISNULL(l.EmployeeId, 0), SUM(l.DebitRon - l.CreditRon)
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId AND a.ChartId = @Statutory
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @AsOf AND (a.Code = N'542' OR a.Code LIKE N'542%')
      AND (l.CurrencyCode IS NULL OR l.CurrencyCode = 'RON')
    GROUP BY ISNULL(l.EmployeeId, 0);

    INSERT INTO @Rows
    SELECT 7, ISNULL(g.EmployeeId, s.EmployeeId), ISNULL(CONCAT(m.LastName, N' ', m.FirstName), N'—'), ISNULL(g.Amount, 0), ISNULL(s.Amount, 0)
    FROM @Ledger542 AS g
    FULL JOIN @Advances AS s ON s.EmployeeId = g.EmployeeId
    LEFT JOIN core.Employee AS m ON m.Id = ISNULL(g.EmployeeId, s.EmployeeId)
    WHERE ISNULL(g.Amount, 0) <> ISNULL(s.Amount, 0);

    -- TVA neexigibila (zona 8, rolul VatPending, 4428, pe partener): TVA-ul partidelor cu TVA la incasare (facturi, avansuri, note de debit, solduri
    -- initiale) minus TVA-ul devenit exigibil pana la data, minus TVA-ul notelor de credit, fara partea lor care a devenit exigibila negativ
    -- (Codul fiscal art. 282 alin. (10); R130; fin.fn_OpenItemPendingVat); la clienti soldul e creditor, la furnizori debitor.
    -- 4428 tine si TVA-ul avizelor nefacturate, al receptiilor nefacturate si al marfii la pret cu amanuntul: notele lor automate nu au partener si nu
    -- intra aici. Partenerul liniei, si al notelor vechi fara partener, vine din fin.ufn_PendingVatLines. Notele manuale fara partener raman vizibile,
    -- pe randul fara nume, pana la inchiderea anului lor.
    DECLARE @VatSub TABLE (PartnerId int PRIMARY KEY, Amount decimal(19,2));
    INSERT INTO @VatSub
    SELECT COALESCE(pe.EffectivePartnerId, v.PartnerId), SUM(CASE WHEN v.Role = 1 THEN -1 ELSE 1 END * v.VatRon)
    FROM fin.fn_OpenItemPendingVat(@CompanyId, @AsOf) AS v
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = v.PartnerId
    GROUP BY COALESCE(pe.EffectivePartnerId, v.PartnerId);

    DECLARE @VatLedger TABLE (PartnerId int PRIMARY KEY, Amount decimal(19,2));
    INSERT INTO @VatLedger
    SELECT COALESCE(pe.EffectivePartnerId, x.PartnerId, 0), SUM(x.Amount)
    FROM fin.ufn_PendingVatLines(@CompanyId, @YearStart, @AsOf) AS x
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = x.PartnerId
    WHERE x.PartnerId IS NOT NULL OR x.IsManual = 1
    GROUP BY COALESCE(pe.EffectivePartnerId, x.PartnerId, 0);

    INSERT INTO @Rows
    SELECT 8, ISNULL(g.PartnerId, s.PartnerId), ISNULL(p.Name, N'—'), ISNULL(g.Amount, 0), ISNULL(s.Amount, 0)
    FROM @VatLedger AS g
    FULL JOIN @VatSub AS s ON s.PartnerId = g.PartnerId
    LEFT JOIN core.Partner AS p ON p.Id = ISNULL(g.PartnerId, s.PartnerId)
    WHERE ISNULL(g.Amount, 0) <> ISNULL(s.Amount, 0);

    SELECT Area, KeyId, KeyName, Ledger, Subledger, Ledger - Subledger AS Difference FROM @Rows ORDER BY Area, KeyName;

    IF @Explain = 0
        RETURN;

    SELECT o.Role AS Area, COALESCE(pe.EffectivePartnerId, o.PartnerId) AS KeyId, q.Id AS QueueId, ISNULL(q.SourceDocumentNumber, o.DocumentNo) AS DocumentNo, q.Reason, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(CAST(o.Amount AS decimal(19,2)) * CAST(o.ExchangeRate AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd) AS Amount
    FROM fin.PostingQueue AS q
    JOIN fin.OpenItem AS o ON o.CompanyId = q.CompanyId AND o.SourceDocumentType = q.SourceDocumentType AND o.SourceDocumentId = q.SourceDocumentId
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = o.PartnerId
    JOIN @Rows AS r ON r.Area = o.Role AND r.KeyId = COALESCE(pe.EffectivePartnerId, o.PartnerId)
    WHERE q.CompanyId = @CompanyId AND q.Status = 1 AND q.AccountingDate <= @AsOf;
END;
