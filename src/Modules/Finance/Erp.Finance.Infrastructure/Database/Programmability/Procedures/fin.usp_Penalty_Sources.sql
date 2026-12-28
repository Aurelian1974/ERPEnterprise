CREATE OR ALTER PROCEDURE fin.usp_Penalty_Sources
    @CompanyId              int,
    @PartnerId              int = NULL,
    @PeriodFrom             date,
    @PeriodTo               date,
    @ExcludeCalculationId   int = NULL
AS
BEGIN
    -- Datele calculului de penalitati (F3 3.10, 4.7 pasul 1): partidele de client (facturi, note de debit, solduri initiale debitoare) scadente
    -- inainte de sfarsitul perioadei si deschise macar o zi din ea, cu conditiile din profil (fara profil: dobanda legala, fara gratie) si ce s-a
    -- calculat deja pe ele in calculele neanulate (in afara de @ExcludeCalculationId, la recalculare); alocarile active pe ele; cate partide
    -- in litigiu s-au exclus (regula 4).
    -- O factura in rate vine cu cate un rand pe scadenta trecuta (ratele din aceeasi zi, impreuna), cu ce s-a calculat pe scadenta aceea (R254); alocarile le
    -- imparte pe rate PenaltyRules.PaymentsOf, in ordinea scadentei. Calculele dinainte de R254 au socotit toata factura de la prima scadenta: zilele lor
    -- raman calculate pentru toate ratele (ChargedThrough), ca sa nu se ceara de doua ori. InvoiceCharged = tot ce s-a calculat pe factura, pe rate sau pe
    -- intreg, pentru plafonul la valoarea ei (InvoiceAmount).
    -- Cifrele (SP-29): Role 1 = client; OpenItem.Kind 1 = factura, 4 = nota de debit, 6 = sold initial; PenaltyCalculationLine.Kind 1 = interval, 2 = suma fixa;
    -- PenaltyCalculationLine.IsInstalment 1 = linia unei rate, 0 = pe toata factura; PenaltyCalculation.Status 4 = anulat; Allocation.Status 1 = activa.
    -- Pe partenerul efectiv (N5.6, SP-24): filtrul cuprinde si partidele celor uniti, iar numele si conditiile sunt ale celui pastrat; pana le trece
    -- consumatorul Finantelor, conditiile celui unit se citesc din fin.fn_MergedPartnerProfile (R159).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Items TABLE (OpenItemId bigint PRIMARY KEY);
    INSERT INTO @Items (OpenItemId)
    SELECT o.Id FROM fin.OpenItem AS o
    WHERE o.CompanyId = @CompanyId AND o.Role = 1 AND o.Kind IN (1, 4, 6) AND o.Amount > 0 AND o.IsDisputed = 0 AND o.DueDate < @PeriodTo
      AND o.DocumentDate <= @PeriodTo AND (o.ClosedAt IS NULL OR o.ClosedAt >= @PeriodFrom)
      AND (@PartnerId IS NULL OR o.PartnerId IN (SELECT PartnerId FROM core.fn_PartnerMembers(@PartnerId)));

    SELECT o.Id AS OpenItemId, p.Id AS PartnerId, p.Name AS PartnerName, o.DocumentNo, r.DueDate, r.Amount, o.CurrencyCode,
        w.RatePerDay, w.GraceDays, w.CapAtPrincipal, w.ApplyFixedRecoveryCost, ISNULL(x.Charged, 0) AS AlreadyCharged, x.ChargedThrough,
        CAST(CASE WHEN x.FixedCount > 0 THEN 1 ELSE 0 END AS bit) AS HasFixedCost, o.Amount AS InvoiceAmount, ISNULL(x.InvoiceCharged, 0) AS InvoiceCharged
    FROM @Items AS i
    JOIN fin.OpenItem AS o ON o.Id = i.OpenItemId
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, o.PartnerId)
    LEFT JOIN fin.PartnerFinanceProfile AS pf ON pf.CompanyId = o.CompanyId AND pf.PartnerId = p.Id AND pf.Role = 1
    LEFT JOIN fin.fn_MergedPartnerProfile(@CompanyId) AS mp ON mp.PartnerId = p.Id AND mp.Role = 1
    CROSS APPLY (SELECT ISNULL(CASE WHEN pf.Id IS NULL THEN mp.PenaltyRatePerDay ELSE pf.PenaltyRatePerDay END, 0) AS RatePerDay,
                     ISNULL(CASE WHEN pf.Id IS NULL THEN mp.PenaltyGraceDays ELSE pf.PenaltyGraceDays END, 0) AS GraceDays,
                     ISNULL(CASE WHEN pf.Id IS NULL THEN mp.PenaltyCapAtPrincipal ELSE pf.PenaltyCapAtPrincipal END, 0) AS CapAtPrincipal,
                     ISNULL(CASE WHEN pf.Id IS NULL THEN mp.ApplyFixedRecoveryCost ELSE pf.ApplyFixedRecoveryCost END, 0) AS ApplyFixedRecoveryCost) AS w
    CROSS APPLY (SELECT o.DueDate, o.Amount WHERE NOT EXISTS (SELECT 1 FROM fin.OpenItemSchedule AS s WHERE s.OpenItemId = o.Id)
                 UNION ALL
                 SELECT s.DueDate, SUM(s.Amount) FROM fin.OpenItemSchedule AS s WHERE s.OpenItemId = o.Id AND s.DueDate < @PeriodTo GROUP BY s.DueDate) AS r
    -- Legatura liniei cu rata se afla intai in tabela derivata: agregatul nu poate combina coloanele ei cu cele ale ratei (Msg 8124).
    OUTER APPLY (SELECT SUM(CASE WHEN h.Kind = 1 AND h.OfInstalment = 1 THEN h.PenaltyAmount END) AS Charged,
                        SUM(CASE WHEN h.Kind = 1 THEN h.PenaltyAmount END) AS InvoiceCharged,
                        MAX(CASE WHEN h.Kind = 1 AND (h.IsInstalment = 0 OR h.OfInstalment = 1) THEN h.ToDate END) AS ChargedThrough,
                        SUM(CASE WHEN h.Kind = 2 THEN 1 ELSE 0 END) AS FixedCount
                 FROM (SELECT l.Kind, l.IsInstalment, l.PenaltyAmount, l.ToDate, CASE WHEN l.IsInstalment = 1 AND l.DueDate = r.DueDate THEN 1 ELSE 0 END AS OfInstalment
                       FROM fin.PenaltyCalculationLine AS l JOIN fin.PenaltyCalculation AS c ON c.Id = l.CalculationId
                       WHERE l.OpenItemId = o.Id AND c.Status <> 4 AND (@ExcludeCalculationId IS NULL OR c.Id <> @ExcludeCalculationId)) AS h) AS x
    ORDER BY p.Name, o.DueDate, o.Id, r.DueDate;

    SELECT a.DebitOpenItemId AS OpenItemId, a.AllocationDate, a.DebitAmount AS Amount
    FROM fin.Allocation AS a JOIN @Items AS i ON i.OpenItemId = a.DebitOpenItemId
    WHERE a.Status = 1
    ORDER BY a.DebitOpenItemId, a.AllocationDate;

    SELECT COUNT(*) FROM fin.OpenItem AS o
    WHERE o.CompanyId = @CompanyId AND o.Role = 1 AND o.Kind IN (1, 4, 6) AND o.Amount > 0 AND o.IsDisputed = 1 AND o.DueDate < @PeriodTo
      AND (o.ClosedAt IS NULL OR o.ClosedAt >= @PeriodFrom)
      AND (@PartnerId IS NULL OR o.PartnerId IN (SELECT PartnerId FROM core.fn_PartnerMembers(@PartnerId)));

    SELECT ValidFrom, Rate FROM fin.ReferenceRate ORDER BY ValidFrom;
END;
