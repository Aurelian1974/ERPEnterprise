CREATE OR ALTER PROCEDURE fa.usp_DepreciationRun_Generate
    @CompanyId          int,
    @UserId             int,
    @PeriodMonth        date,
    @TransactionTypeId  int,
    @GeneratedBy        tinyint,
    @Simulate           bit = 0
AS
BEGIN
    -- Ciorna fisei de amortizare lunare AML (02.15 M3 3.2; pasul M3.4), set-based, fara cursoare (SP-11): planurile sunt deja calculate (M3.2, M3.3).
    -- 1. Liniile REGULAR: cota din planul curent al lunii pe fiecare regim al fiselor in functiune, in conservare sau amortizate complet pe alt regim.
    -- 2. Liniile CATCH_UP: lunile planului dintr-o luna deja validata in care regimul nu are amortizare (PIF sau preluare inregistrate dupa calcul,
    --    plan refacut retroactiv), cu motiv; nu pe unitati produse (unitatile se cumuleaza in citirile urmatoare, M3 4.1).
    -- 3. Centrul de cost de la sfarsitul lunii (decizia 4) si exceptiile (blocanta numai lipsa centrului de cost cu DepreciationByCostCenter = 1).
    -- 4. Liniile SURPLUS_TRANSFER (M4.4, RevaluationSurplusTransfer = 1): pe BOOK si pe TAX (grupele cu RevaluationAffectsTax) cu rezerva din reevaluare,
    --    diferenta dintre amortizarea lunii (pe valoarea reevaluata) si cota planului-umbra la cost istoric (la metoda liniara refacuta lunar din
    --    jurnal; la celelalte metode HistoricalDepreciation a primei reevaluari, raspunsul 5 al expertului contabil), cel mult
    --    rezerva ramasa; o linie pe regim, in luna documentului. Pe BOOK da nota 105 = 1175, pe TAX rezerva devenita impozabila.
    -- 5. Liniile GRANT_RELEASE (pasul M7.8): pe BOOK, la fisele intrate prin donatie sau plus la inventar cu sold de reluat (fa.tvf_AssetGrant),
    --    cota din amortizarea lunii corespunzatoare partii din valoarea neta acoperite de sold (soldul / valoarea neta de la inceputul lunii, ca si la
--    fisele care au primit restul la compunere), cel mult soldul; in luna in care fisa
    --    se amortizeaza complet, tot soldul. Da nota 4753/4754 = 7584 (OMFP 1802 pct. 394 alin. (3), functiunea contului 475).
    -- Ciorna existenta a lunii se regenereaza; luna validata e refuzata (65255). Cu @Simulate = 1 nu scrie nimic si intoarce aceleasi agregate ca _Get.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Reluarea subventiei (rata x rest / valoare neta): operanzii sunt adusi la decimal(14,2) x decimal(13,2) / decimal(19,4), ca raportul sa ajunga
    -- la functia de rotunjire cu 10 zecimale, nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca
    -- inainte, fara eroarea 8115.

    DECLARE @MonthEnd date = EOMONTH(@PeriodMonth), @RunId bigint, @Status tinyint;
    SELECT @RunId = Id, @Status = Status
    FROM fa.DepreciationRun WITH (UPDLOCK, HOLDLOCK)
    WHERE CompanyId = @CompanyId AND PeriodMonth = @PeriodMonth AND Status IN (1, 3);

    IF @Status = 3 AND @Simulate = 0
        THROW 65255, N'Amortizarea lunii este deja validată; pentru o corecție stornați întâi documentul lunii.', 1;

    DECLARE @ByCostCenter bit = ISNULL((SELECT DepreciationByCostCenter FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId), 1);

    CREATE TABLE #Lines (
        AssetId       bigint         NOT NULL,
        AssetBookId   bigint         NOT NULL,
        BookCode      varchar(4)     COLLATE DATABASE_DEFAULT NOT NULL,
        AssetGroupId  int            NOT NULL,
        CostCenterId  int            NULL,
        LineKind      varchar(20)    COLLATE DATABASE_DEFAULT NOT NULL,
        PlanMonth     date           NOT NULL,
        Amount        decimal(19,2)  NOT NULL,
        Units         decimal(19,4)  NULL,
        IsLastMonth   bit            NOT NULL,
        Reason        nvarchar(300)  COLLATE DATABASE_DEFAULT NULL,
        PRIMARY KEY (AssetBookId, LineKind, PlanMonth)
    );
    CREATE TABLE #Exceptions (
        AssetId     bigint         NOT NULL,
        BookCode    varchar(4)     COLLATE DATABASE_DEFAULT NULL,
        Kind        varchar(30)    COLLATE DATABASE_DEFAULT NOT NULL,
        IsBlocking  bit            NOT NULL,
        Detail      nvarchar(300)  COLLATE DATABASE_DEFAULT NULL
    );

    -- Lunile cu amortizare deja inregistrata pe regim (dupa storno, randurile se anuleaza intre ele).
    CREATE TABLE #Done (AssetId bigint NOT NULL, BookCode varchar(4) COLLATE DATABASE_DEFAULT NOT NULL, PeriodDate date NOT NULL,
        PRIMARY KEY (AssetId, BookCode, PeriodDate));
    INSERT INTO #Done (AssetId, BookCode, PeriodDate)
    SELECT g.AssetId, g.BookCode, g.PeriodDate
    FROM fa.AssetLedger AS g
    JOIN fa.Asset AS a ON a.Id = g.AssetId
    WHERE a.CompanyId = @CompanyId AND g.MovementType = 'DEPRECIATION' AND g.PeriodDate <= @PeriodMonth
    GROUP BY g.AssetId, g.BookCode, g.PeriodDate
    HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0;

    INSERT INTO #Lines (AssetId, AssetBookId, BookCode, AssetGroupId, LineKind, PlanMonth, Amount, Units, IsLastMonth)
    SELECT a.Id, b.Id, b.BookCode, a.AssetGroupId, 'REGULAR', s.PeriodMonth, s.Amount, s.Units, 0
    FROM fa.DepreciationSchedule AS s
    JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    WHERE s.IsCurrent = 1 AND s.PeriodMonth = @PeriodMonth AND s.IsSuspended = 0 AND s.Amount > 0
      AND a.CompanyId = @CompanyId AND a.Status IN (2, 3, 4) AND (b.IsSuspended = 0 OR b.SuspendedFrom > s.PeriodMonth)
      AND NOT EXISTS (SELECT 1 FROM #Done AS d WHERE d.AssetId = a.Id AND d.BookCode = b.BookCode AND d.PeriodDate = s.PeriodMonth);

    INSERT INTO #Lines (AssetId, AssetBookId, BookCode, AssetGroupId, LineKind, PlanMonth, Amount, Units, IsLastMonth, Reason)
    SELECT a.Id, b.Id, b.BookCode, a.AssetGroupId, 'CATCH_UP', s.PeriodMonth, s.Amount, s.Units, 0,
           CONCAT(N'Recuperarea lunii ', FORMAT(s.PeriodMonth, 'MM.yyyy'), N': ',
                  CASE s.SourceDocumentType
                      WHEN 'FixedAssets.AssetCommissioning' THEN N'PIF înregistrat după calculul lunii'
                      WHEN 'FixedAssets.AssetIntake' THEN N'fișă înregistrată după calculul lunii'
                      ELSE N'plan refăcut după calculul lunii' END)
    FROM fa.DepreciationSchedule AS s
    JOIN fa.AssetBook AS b ON b.Id = s.AssetBookId
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
    WHERE s.IsCurrent = 1 AND s.PeriodMonth < @PeriodMonth AND s.IsSuspended = 0 AND s.Amount > 0 AND p.Method <> 4
      AND a.CompanyId = @CompanyId AND a.Status IN (2, 3, 4) AND (b.IsSuspended = 0 OR b.SuspendedFrom > s.PeriodMonth)
      AND EXISTS (SELECT 1 FROM fa.DepreciationRun AS r WHERE r.CompanyId = @CompanyId AND r.PeriodMonth = s.PeriodMonth AND r.Status = 3)
      AND NOT EXISTS (SELECT 1 FROM #Done AS d WHERE d.AssetId = a.Id AND d.BookCode = b.BookCode AND d.PeriodDate = s.PeriodMonth);

    -- Ultima luna a planului: dupa ea regimul nu mai are rate, iar valoarea ramasa e cea reziduala.
    UPDATE l
    SET IsLastMonth = 1
    FROM #Lines AS l
    JOIN fa.AssetBook AS b ON b.Id = l.AssetBookId
    JOIN fa.DepreciationSchedule AS s ON s.AssetBookId = l.AssetBookId AND s.PeriodMonth = l.PlanMonth AND s.IsCurrent = 1
    WHERE s.ClosingNet = b.SalvageValue
      AND NOT EXISTS (SELECT 1 FROM fa.DepreciationSchedule AS n WHERE n.AssetBookId = l.AssetBookId AND n.IsCurrent = 1 AND n.PeriodMonth > l.PlanMonth AND n.Amount > 0);

    UPDATE l
    SET CostCenterId = c.CostCenterId
    FROM #Lines AS l
    CROSS APPLY (
        SELECT TOP (1) pl.CostCenterId
        FROM fa.AssetPlacement AS pl
        WHERE pl.AssetId = l.AssetId AND pl.ValidFrom <= @MonthEnd AND (pl.ValidTo IS NULL OR pl.ValidTo >= @MonthEnd)
        ORDER BY pl.ValidFrom DESC
    ) AS c;

    IF @ByCostCenter = 1
        INSERT INTO #Exceptions (AssetId, BookCode, Kind, IsBlocking, Detail)
        SELECT DISTINCT l.AssetId, 'BOOK', 'COST_CENTER_MISSING', 1, N'Fișa nu are centru de cost la sfârșitul lunii; completați-l printr-un bon de mișcare.'
        FROM #Lines AS l
        WHERE l.BookCode = 'BOOK' AND l.CostCenterId IS NULL;

    INSERT INTO #Exceptions (AssetId, BookCode, Kind, IsBlocking, Detail)
    SELECT a.Id, NULL, 'NO_COMMISSIONING', 0, CONCAT(N'Fără PIF de ', DATEDIFF(DAY, a.IntakeDate, @MonthEnd), N' zile.')
    FROM fa.Asset AS a
    WHERE a.CompanyId = @CompanyId AND a.Status = 1 AND a.IntakeDate <= DATEADD(DAY, -30, @MonthEnd);

    INSERT INTO #Exceptions (AssetId, BookCode, Kind, IsBlocking, Detail)
    SELECT a.Id, b.BookCode, 'NO_READING', 0, N'Fără citirea lunii: cota e 0.'
    FROM fa.AssetBook AS b
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId AND p.Method = 4
    WHERE a.CompanyId = @CompanyId AND a.Status IN (2, 3) AND (b.IsSuspended = 0 OR b.SuspendedFrom > @PeriodMonth) AND b.DepreciationStart <= @PeriodMonth
      AND NOT EXISTS (SELECT 1 FROM fa.AssetUsageReading AS r WHERE r.AssetId = a.Id AND r.PeriodMonth = @PeriodMonth)
      AND NOT EXISTS (SELECT 1 FROM #Done AS d WHERE d.AssetId = a.Id AND d.BookCode = b.BookCode AND d.PeriodDate = @PeriodMonth);

    INSERT INTO #Exceptions (AssetId, BookCode, Kind, IsBlocking, Detail)
    SELECT a.Id, b.BookCode, 'SUSPENDED', 0, N'Regim suspendat (conservare): fără amortizare în lună.'
    FROM fa.AssetBook AS b
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    WHERE a.CompanyId = @CompanyId AND a.Status IN (2, 3) AND b.IsSuspended = 1 AND ISNULL(b.SuspendedFrom, @PeriodMonth) <= @PeriodMonth;

    INSERT INTO #Exceptions (AssetId, BookCode, Kind, IsBlocking, Detail)
    SELECT l.AssetId, l.BookCode, 'FULLY_DEPRECIATED', 0, N'Amortizat complet cu această lună.'
    FROM #Lines AS l
    WHERE l.IsLastMonth = 1;

    IF ISNULL((SELECT RevaluationSurplusTransfer FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId), 1) = 1
        INSERT INTO #Lines (AssetId, AssetBookId, BookCode, AssetGroupId, CostCenterId, LineKind, PlanMonth, Amount, Units, IsLastMonth)
        SELECT t.AssetId, t.AssetBookId, t.BookCode, t.AssetGroupId, t.CostCenterId, 'SURPLUS_TRANSFER', @PeriodMonth,
               CASE WHEN t.Difference < t.Reserve THEN t.Difference ELSE t.Reserve END, NULL, 0
        FROM (
            SELECT l.AssetId, l.AssetBookId, l.BookCode, l.AssetGroupId, MAX(l.CostCenterId) AS CostCenterId, MAX(v.RevaluationReserve) AS Reserve,
                   CAST(SUM(CASE WHEN l.Amount > r.HistoricalRate THEN l.Amount - r.HistoricalRate ELSE 0 END) AS decimal(19,2)) AS Difference
            FROM #Lines AS l
            JOIN fa.Asset AS a ON a.Id = l.AssetId
            JOIN fa.AssetGroup AS gr ON gr.Id = a.AssetGroupId
            JOIN fa.AssetBook AS bk ON bk.Id = l.AssetBookId
            JOIN fa.DepreciationProfile AS pr ON pr.Id = bk.DepreciationProfileId
            JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = l.AssetId AND v.BookCode = l.BookCode
            CROSS APPLY (
                SELECT TOP (1) x.HistoricalDepreciation
                FROM fa.AssetValueChangeBook AS x
                JOIN fa.AssetValueChangeLine AS xl ON xl.Id = x.AssetValueChangeLineId
                JOIN fa.AssetValueChange AS xd ON xd.Id = xl.AssetValueChangeId
                WHERE x.AssetBookId = l.AssetBookId AND xd.ChangeKind = 'REVALUATION' AND xd.Status = 3 AND x.HistoricalDepreciation IS NOT NULL
                ORDER BY xd.ValidatedAt
            ) AS h
            -- Planul-umbra la cost istoric (raspunsul 5 al expertului contabil): la metoda liniara, valoarea ramasa la cost istoric (brutul fara
            -- reevaluari, cu investitiile; amortizarea fara reevaluari, minus transferurile deja facute, adica partea istorica a cotelor de dupa
            -- reevaluare) impartita la lunile ramase din planul curent, deci refacuta la orice schimbare a duratei. La celelalte metode ramane cota
            -- istorica fixata la prima reevaluare.
            OUTER APPLY (
                SELECT SUM(CASE WHEN g.MovementType = 'REVALUATION' THEN 0 ELSE g.GrossDelta END) AS Gross,
                       SUM(CASE WHEN g.MovementType = 'REVALUATION' THEN 0 ELSE g.DepreciationDelta END)
                       + SUM(CASE WHEN g.MovementType = 'REVALUATION_TRANSFER' THEN g.ReserveDelta ELSE 0 END) AS Depreciation
                FROM fa.AssetLedger AS g
                WHERE g.AssetId = l.AssetId AND g.BookCode = l.BookCode
            ) AS hs
            OUTER APPLY (
                SELECT COUNT(*) AS Months
                FROM fa.DepreciationSchedule AS s
                WHERE s.AssetBookId = l.AssetBookId AND s.IsCurrent = 1 AND s.PeriodMonth >= @PeriodMonth AND s.IsSuspended = 0 AND s.Amount > 0
            ) AS rm
            CROSS APPLY (
                SELECT CASE WHEN pr.Method = 1 AND rm.Months > 0
                            THEN CASE WHEN hs.Gross - hs.Depreciation > 0 THEN (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount((hs.Gross - hs.Depreciation) / rm.Months, @AmountDecimals, @RoundingMode) AS rnd) ELSE 0 END
                            ELSE h.HistoricalDepreciation END AS HistoricalRate
            ) AS r
            WHERE l.LineKind IN ('REGULAR', 'CATCH_UP') AND v.RevaluationReserve > 0
              AND (l.BookCode = 'BOOK' OR (l.BookCode = 'TAX' AND gr.RevaluationAffectsTax = 1))
            GROUP BY l.AssetId, l.AssetBookId, l.BookCode, l.AssetGroupId
        ) AS t
        WHERE t.Difference > 0;

    INSERT INTO #Lines (AssetId, AssetBookId, BookCode, AssetGroupId, CostCenterId, LineKind, PlanMonth, Amount, Units, IsLastMonth)
    SELECT t.AssetId, t.AssetBookId, 'BOOK', t.AssetGroupId, t.CostCenterId, 'GRANT_RELEASE', @PeriodMonth,
           CASE WHEN t.IsLast = 1 OR p.Proposed >= t.Remaining THEN t.Remaining ELSE p.Proposed END, NULL, 0
    FROM (
        SELECT l.AssetId, l.AssetBookId, l.AssetGroupId, MAX(l.CostCenterId) AS CostCenterId, MAX(CAST(l.IsLastMonth AS tinyint)) AS IsLast,
               MAX(g.Remaining) AS Remaining,
               SUM(l.Amount) AS Amount, NULLIF(MAX(v.GrossValue - v.AccumulatedDepreciation - v.Impairment), 0) AS NetValue
        FROM #Lines AS l
        JOIN fa.tvf_AssetGrant(@CompanyId) AS g ON g.AssetId = l.AssetId
        JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = l.AssetId AND v.BookCode = 'BOOK'
        WHERE l.BookCode = 'BOOK' AND l.LineKind IN ('REGULAR', 'CATCH_UP') AND g.Remaining > 0
        GROUP BY l.AssetId, l.AssetBookId, l.AssetGroupId
    ) AS t
    CROSS APPLY (SELECT CAST(rnd.Amount AS decimal(19,2)) AS Proposed FROM core.fn_RoundAmount(ISNULL(TRY_CAST(t.Amount AS decimal(14,2)) * TRY_CAST(t.Remaining AS decimal(13,2)) / TRY_CAST(t.NetValue AS decimal(19,4)), t.Amount * t.Remaining / t.NetValue), @AmountDecimals, @RoundingMode) AS rnd) AS p
    WHERE p.Proposed > 0 OR t.IsLast = 1;

    DECLARE @Book decimal(19,2), @Tax decimal(19,2), @Ifrs decimal(19,2), @Surplus decimal(19,2), @Assets int;
    SELECT @Book = ISNULL(SUM(CASE WHEN BookCode = 'BOOK' AND LineKind IN ('REGULAR', 'CATCH_UP') THEN Amount END), 0),
           @Tax = ISNULL(SUM(CASE WHEN BookCode = 'TAX' AND LineKind IN ('REGULAR', 'CATCH_UP') THEN Amount END), 0),
           @Ifrs = ISNULL(SUM(CASE WHEN BookCode = 'IFRS' AND LineKind IN ('REGULAR', 'CATCH_UP') THEN Amount END), 0),
           @Surplus = ISNULL(SUM(CASE WHEN BookCode = 'BOOK' AND LineKind = 'SURPLUS_TRANSFER' THEN Amount END), 0),
           @Assets = COUNT(DISTINCT AssetId)
    FROM #Lines;

    IF @Simulate = 1
    BEGIN
        SELECT CAST(NULL AS bigint) AS Id, @PeriodMonth AS PeriodMonth, CAST(NULL AS nvarchar(30)) AS Number, CAST(0 AS tinyint) AS Status,
               @Book AS BookAmount, @Tax AS TaxAmount, @Ifrs AS IfrsAmount, @Surplus AS SurplusAmount, @Assets AS AssetCount;
        SELECT l.BookCode, l.AssetGroupId, g.Code AS AssetGroupCode, g.Name AS AssetGroupName, g.DepreciationAccountCode, l.CostCenterId, cc.Code AS CostCenterCode,
               l.LineKind, SUM(l.Amount) AS Amount, COUNT(*) AS Lines
        FROM #Lines AS l
        JOIN fa.AssetGroup AS g ON g.Id = l.AssetGroupId
        LEFT JOIN core.DimensionValue AS cc ON cc.Id = l.CostCenterId
        GROUP BY l.BookCode, l.AssetGroupId, g.Code, g.Name, g.DepreciationAccountCode, l.CostCenterId, cc.Code, l.LineKind
        ORDER BY l.BookCode, g.Code, cc.Code, l.LineKind;
        SELECT e.AssetId, a.InventoryNumber, a.Name, e.BookCode, e.Kind, e.IsBlocking, e.Detail
        FROM #Exceptions AS e
        JOIN fa.Asset AS a ON a.Id = e.AssetId
        ORDER BY e.IsBlocking DESC, e.Kind, a.InventoryNumber;
        SELECT l.AssetId, a.InventoryNumber, a.Name, l.BookCode, l.PlanMonth, l.Amount, l.Reason
        FROM #Lines AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE l.LineKind = 'CATCH_UP'
        ORDER BY a.InventoryNumber, l.BookCode, l.PlanMonth;
        RETURN;
    END;

    IF @RunId IS NULL
    BEGIN
        INSERT INTO fa.DepreciationRun (CompanyId, TransactionTypeId, PeriodMonth, AccountingDate, Status, BookAmount, TaxAmount, IfrsAmount, SurplusAmount,
            AssetCount, GeneratedBy, GeneratedAt, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @PeriodMonth, @MonthEnd, 1, @Book, @Tax, @Ifrs, @Surplus, @Assets, @GeneratedBy, SYSUTCDATETIME(), @UserId);
        SET @RunId = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DELETE FROM fa.DepreciationRunLine WHERE DepreciationRunId = @RunId;
        DELETE FROM fa.DepreciationRunException WHERE DepreciationRunId = @RunId;
        UPDATE fa.DepreciationRun
        SET TransactionTypeId = @TransactionTypeId, BookAmount = @Book, TaxAmount = @Tax, IfrsAmount = @Ifrs, SurplusAmount = @Surplus, AssetCount = @Assets,
            GeneratedBy = @GeneratedBy, GeneratedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @RunId;
    END;

    INSERT INTO fa.DepreciationRunLine (DepreciationRunId, AssetId, BookCode, AssetGroupId, CostCenterId, LineKind, PlanMonth, Amount, Units, IsLastMonth, Reason)
    SELECT @RunId, AssetId, BookCode, AssetGroupId, CostCenterId, LineKind, PlanMonth, Amount, Units, IsLastMonth, Reason
    FROM #Lines;

    INSERT INTO fa.DepreciationRunException (DepreciationRunId, AssetId, BookCode, Kind, IsBlocking, Detail)
    SELECT @RunId, AssetId, BookCode, Kind, IsBlocking, Detail
    FROM #Exceptions;

    SELECT @RunId AS Id;
END;
