CREATE OR ALTER PROCEDURE fin.usp_PartnerPaymentBehavior_Recalculate
    @CompanyId     int,
    @AsOf          date,
    @HistoryMonths int,
    @UserId        int
AS
BEGIN
    -- Istoricul de plata pe intervale de intarziere (F5 3.4), pe client si pe firma (PartnerId NULL), dintr-o singura trecere pe seturi:
    -- alocarile active ale facturilor de client pe plati din ultimele @HistoryMonths luni; zilele de intarziere = data alocarii - scadenta,
    -- suma = valoarea in lei a facturii stinse. Randurile vechi se inlocuiesc.
    -- Pe clientul efectiv (N5.6, SP-24): facturile celor uniti intra in istoricul celui pastrat.
    -- La o factura in rate, o alocare stinge ratele in ordinea scadentei (F3 3.1): fiecare parte a ei are intarzierea ratei pe care o stinge (R254).
    -- Cifrele (SP-29): Allocation.Status 1 = activa; OpenItem.Role 1 = client; Kind 1 = factura, 3 = factura de avans, 4 = nota de debit, 5 = plata,
    -- 6 = sold initial.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    EXEC fin.usp_PaymentDelayBucket_Ensure @CompanyId = @CompanyId, @UserId = @UserId;

    DECLARE @From date = DATEADD(MONTH, -@HistoryMonths, @AsOf);
    CREATE TABLE #Paid (PartnerId int NOT NULL, OpenItemId bigint NOT NULL, DaysLate int NOT NULL, AmountRon decimal(19,2) NOT NULL, BucketId int NOT NULL);

    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Cat s-a stins din factura inaintea alocarii (toate alocarile active, nu numai platile), numai la facturile in rate.
    CREATE TABLE #Before (AllocationId bigint NOT NULL PRIMARY KEY, Amount decimal(19,2) NOT NULL);
    INSERT INTO #Before (AllocationId, Amount)
    SELECT a.Id, SUM(a.DebitAmount) OVER (PARTITION BY a.DebitOpenItemId ORDER BY a.AllocationDate, a.Id ROWS UNBOUNDED PRECEDING) - a.DebitAmount
    FROM fin.Allocation AS a
    WHERE a.CompanyId = @CompanyId AND a.Status = 1 AND EXISTS (SELECT 1 FROM fin.OpenItemSchedule AS s WHERE s.OpenItemId = a.DebitOpenItemId);

    INSERT INTO #Paid (PartnerId, OpenItemId, DaysLate, AmountRon, BucketId)
    SELECT COALESCE(e.EffectivePartnerId, i.PartnerId), i.Id, d.DaysLate, r.AmountRon, b.Id
    FROM fin.Allocation AS a
    JOIN fin.OpenItem AS i ON i.Id = a.DebitOpenItemId
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = i.PartnerId
    JOIN fin.OpenItem AS p ON p.Id = a.CreditOpenItemId
    LEFT JOIN #Before AS f ON f.AllocationId = a.Id
    CROSS APPLY (SELECT i.DueDate, a.AmountRonDebit AS AmountRon WHERE f.AllocationId IS NULL
                 UNION ALL
                 -- Partea alocarii din fiecare rata; leii ei, dupa cat s-a asezat din alocare pana la sfarsitul ratei, ca partile sa dea exact leii alocarii. Tipurile
                 -- inguste ale deimpartitului tin 10 zecimale; o valoare care nu incape in ele se calculeaza direct (ca in fin.usp_FxExposure_Report).
                 SELECT s.DueDate, CAST(upTo.Amount - before.Amount AS decimal(19,2))
                 FROM (SELECT t.DueDate, SUM(t.Amount) OVER (ORDER BY t.DueDate, t.Id ROWS UNBOUNDED PRECEDING) AS Through, t.Amount
                       FROM fin.OpenItemSchedule AS t WHERE t.OpenItemId = i.Id) AS s
                 CROSS APPLY (SELECT CASE WHEN s.Through - s.Amount > f.Amount THEN s.Through - s.Amount ELSE f.Amount END AS Lower,
                                     CASE WHEN s.Through < f.Amount + a.DebitAmount THEN s.Through ELSE f.Amount + a.DebitAmount END AS Upper) AS v
                 CROSS APPLY core.fn_RoundMagnitude(ISNULL(TRY_CAST(a.AmountRonDebit AS decimal(15,2)) * TRY_CAST(v.Upper - f.Amount AS decimal(14,2)) / a.DebitAmount, a.AmountRonDebit * (v.Upper - f.Amount) / a.DebitAmount), @AmountDecimals, @RoundingMode) AS upTo
                 CROSS APPLY core.fn_RoundMagnitude(ISNULL(TRY_CAST(a.AmountRonDebit AS decimal(15,2)) * TRY_CAST(v.Lower - f.Amount AS decimal(14,2)) / a.DebitAmount, a.AmountRonDebit * (v.Lower - f.Amount) / a.DebitAmount), @AmountDecimals, @RoundingMode) AS before
                 WHERE v.Upper > v.Lower) AS r
    CROSS APPLY (SELECT DATEDIFF(DAY, r.DueDate, a.AllocationDate) AS DaysLate) AS d
    CROSS APPLY (SELECT TOP (1) x.Id FROM fin.PaymentDelayBucket AS x
                 WHERE x.CompanyId = @CompanyId AND (x.DaysFrom IS NULL OR d.DaysLate >= x.DaysFrom) AND (x.DaysTo IS NULL OR d.DaysLate <= x.DaysTo)
                 ORDER BY x.SortOrder) AS b
    WHERE a.CompanyId = @CompanyId AND a.Status = 1 AND a.AllocationDate > @From AND a.AllocationDate <= @AsOf
      AND i.Role = 1 AND i.Kind IN (1, 3, 4, 6) AND p.Kind = 5;

    BEGIN TRANSACTION;

    DELETE FROM fin.PartnerPaymentBehavior WHERE CompanyId = @CompanyId;

    INSERT INTO fin.PartnerPaymentBehavior (CompanyId, PartnerId, SampleInvoices, SampleAmountRon, AvgDaysLate, CalculatedAt)
    SELECT @CompanyId, PartnerId, COUNT(DISTINCT OpenItemId), SUM(AmountRon),
           CAST(ISNULL(SUM(AmountRon * DaysLate) / NULLIF(SUM(AmountRon), 0), 0) AS decimal(9,2)), SYSUTCDATETIME()
    FROM #Paid
    GROUP BY GROUPING SETS ((PartnerId), ());

    INSERT INTO fin.PartnerPaymentBehaviorBucket (BehaviorId, BucketId, AmountShare, AvgDaysLate)
    SELECT h.Id, b.Id, CAST(ISNULL(SUM(p.AmountRon), 0) / h.SampleAmountRon AS decimal(9,6)),
           CAST(ISNULL(SUM(p.AmountRon * p.DaysLate) / NULLIF(SUM(p.AmountRon), 0), 0) AS decimal(9,2))
    FROM fin.PartnerPaymentBehavior AS h
    JOIN fin.PaymentDelayBucket AS b ON b.CompanyId = h.CompanyId
    LEFT JOIN #Paid AS p ON p.BucketId = b.Id AND (h.PartnerId IS NULL OR p.PartnerId = h.PartnerId)
    WHERE h.CompanyId = @CompanyId AND h.SampleAmountRon > 0
    GROUP BY h.Id, b.Id, h.SampleAmountRon;

    COMMIT TRANSACTION;

    SELECT COUNT(*) AS Partners FROM fin.PartnerPaymentBehavior WHERE CompanyId = @CompanyId AND PartnerId IS NOT NULL;
END;
