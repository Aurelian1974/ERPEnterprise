CREATE OR ALTER PROCEDURE fin.usp_FxExposure_Report
    @CompanyId        int,
    @AsOf             date,
    @IncludeAdvances  bit = 0
AS
BEGIN
    -- Pozitia valutara la o data (F4 10; macheta f4-03): elementele in valuta cu suma in moneda lor (cu semnul: active +, pasive −) si
    -- valoarea contabila in lei. Category: 1 conturi si case, 2 creante, 3 efecte comerciale, 4 datorii. Facturile in lei indexate intra in
    -- valuta de referinta. Avansurile doar cu @IncludeAdvances. Numele e al partenerului efectiv (N5.6, SP-24).
    -- O factura in rate apare cu cate un rand pe rata ramasa, cu scadenta si partea ei din suma si din lei (R254).
    -- Cifrele (SP-29): TreasuryAccount.Kind 2 = casa; OpenItem.Kind 8 = efect comercial; Allocation.Status 1 = activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Impartirile (proportii): deimpartitul e adus la decimal(15,2) x decimal(14,2), ca raportul sa ajunga la functia de rotunjire cu 10 zecimale,
    -- nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca inainte, fara eroarea 8115.

    DECLARE @Treasury TABLE (TreasuryAccountId int PRIMARY KEY, Code nvarchar(30), Kind tinyint, CurrencyCode char(3), GlAccountCode nvarchar(20),
                             Balance decimal(19,2), CarryingAmountRon decimal(19,2), MissingRates int);
    INSERT INTO @Treasury EXEC fin.usp_TreasuryFx_Values @CompanyId = @CompanyId, @AsOf = @AsOf;

    -- Restul fiecarei partide la @AsOf, in moneda ei, in cea raportata si in lei. Se strange intai: impartit pe rate in aceeasi interogare, expresiile imbricate
    -- depasesc limita serverului.
    CREATE TABLE #Items (OpenItemId bigint NOT NULL PRIMARY KEY, OpenAsOf decimal(19,2) NOT NULL, ForeignAsOf decimal(19,2) NOT NULL, Carrying decimal(19,2) NOT NULL);
    INSERT INTO #Items (OpenItemId, OpenAsOf, ForeignAsOf, Carrying)
    SELECT x.Id, x.OpenAsOf, x.ForeignAsOf, x.Carrying
    FROM (SELECT o.Id, o.OpenAmount + ISNULL(d.Amount, 0) - ISNULL(c.Amount, 0) AS OpenAsOf,
                 CASE WHEN o.IndexCurrencyCode IS NULL THEN o.OpenAmount + ISNULL(d.Amount, 0) - ISNULL(c.Amount, 0)
                      ELSE (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(ISNULL(TRY_CAST(o.IndexedAmount AS decimal(15,2)) * TRY_CAST(o.OpenAmount + ISNULL(d.Amount, 0) - ISNULL(c.Amount, 0) AS decimal(14,2)) / o.Amount, o.IndexedAmount * (o.OpenAmount + ISNULL(d.Amount, 0) - ISNULL(c.Amount, 0)) / o.Amount), @AmountDecimals, @RoundingMode) AS rnd) END AS ForeignAsOf,
                 o.OpenAmountRon + ISNULL(d.Ron, 0) - ISNULL(c.Ron, 0) AS Carrying
          FROM fin.OpenItem AS o
          OUTER APPLY (SELECT SUM(a.DebitAmount) AS Amount, SUM(a.AmountRonDebit) AS Ron FROM fin.Allocation AS a
                       WHERE a.DebitOpenItemId = o.Id AND a.Status = 1 AND a.AllocationDate > @AsOf) AS d
          OUTER APPLY (SELECT SUM(a.CreditAmount) AS Amount, SUM(a.AmountRonCredit) AS Ron FROM fin.Allocation AS a
                       WHERE a.CreditOpenItemId = o.Id AND a.Status = 1 AND a.AllocationDate > @AsOf) AS c
          WHERE o.CompanyId = @CompanyId AND (o.CurrencyCode <> 'RON' OR o.IndexCurrencyCode IS NOT NULL) AND o.DocumentDate <= @AsOf
            AND (o.IsMonetary = 1 OR @IncludeAdvances = 1)) AS x
    WHERE x.ForeignAsOf <> 0;

    SELECT CAST(1 AS tinyint) AS Category, t.CurrencyCode, t.Code AS Name, CASE WHEN t.Kind = 2 THEN N'casă' ELSE N'cont bancar' END AS Description,
        CAST(NULL AS date) AS DueDate, t.Balance AS Amount, t.CarryingAmountRon
    FROM @Treasury AS t
    WHERE t.Balance <> 0
    UNION ALL
    SELECT CAST(CASE WHEN o.Kind = 8 THEN 3 WHEN x.ForeignAsOf > 0 THEN 2 ELSE 4 END AS tinyint), COALESCE(o.IndexCurrencyCode, o.CurrencyCode), p.Name, o.DocumentNo, r.DueDate,
        CAST(foreignUpTo.Amount - foreignLater.Amount AS decimal(19,2)), CAST(ronUpTo.Amount - ronLater.Amount AS decimal(19,2))
    FROM #Items AS x
    JOIN fin.OpenItem AS o ON o.Id = x.OpenItemId
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, o.PartnerId)
    -- Partea ratei din suma in valuta si din lei: proportional cu restul, ca diferenta, deci randurile dau exact totalul facturii.
    CROSS APPLY fin.fn_OpenItem_DueParts(o.Id, o.DueDate, x.OpenAsOf) AS r
    CROSS APPLY core.fn_RoundMagnitude(ISNULL(TRY_CAST(x.ForeignAsOf AS decimal(15,2)) * TRY_CAST(r.Later + r.Amount AS decimal(14,2)) / x.OpenAsOf, x.ForeignAsOf * (r.Later + r.Amount) / x.OpenAsOf), @AmountDecimals, @RoundingMode) AS foreignUpTo
    CROSS APPLY core.fn_RoundMagnitude(ISNULL(TRY_CAST(x.ForeignAsOf AS decimal(15,2)) * TRY_CAST(r.Later AS decimal(14,2)) / x.OpenAsOf, x.ForeignAsOf * r.Later / x.OpenAsOf), @AmountDecimals, @RoundingMode) AS foreignLater
    CROSS APPLY core.fn_RoundMagnitude(ISNULL(TRY_CAST(x.Carrying AS decimal(15,2)) * TRY_CAST(r.Later + r.Amount AS decimal(14,2)) / x.OpenAsOf, x.Carrying * (r.Later + r.Amount) / x.OpenAsOf), @AmountDecimals, @RoundingMode) AS ronUpTo
    CROSS APPLY core.fn_RoundMagnitude(ISNULL(TRY_CAST(x.Carrying AS decimal(15,2)) * TRY_CAST(r.Later AS decimal(14,2)) / x.OpenAsOf, x.Carrying * r.Later / x.OpenAsOf), @AmountDecimals, @RoundingMode) AS ronLater
    ORDER BY CurrencyCode, Category, Name, Description, DueDate;
END;
