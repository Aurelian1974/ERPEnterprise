CREATE OR ALTER PROCEDURE purch.usp_LeadTimeProposal_Refresh
    @CompanyId int,
    @Since     date,
    @Threshold decimal(9,4)
AS
BEGIN
    -- Propunerile de termen de livrare (02.04 A7 3.2): termenul real pe ultimele 6 luni (media zilelor ponderata cu valoarea) fata de termenul declarat;
    -- diferenta peste prag produce o propunere deschisa. Pe furnizor: fata de SupplierTerms.LeadTimeDays, din instantaneele lunare. Pe varianta: fata de
    -- SupplierItem.LeadTimeDays (randul firmei inaintea celui de grup), din NIR-urile validate legate de comenzi trimise, cu aceeasi regula a zilelor ca
    -- instantaneul (de la ziua Romaniei a trimiterii pana la data NIR-ului). Intoarce propunerile create acum.
    -- Recalcularea ruleaza zilnic: daca ultima propunere a fost respinsa, revine numai cu alt termen declarat sau alt termen propus (R96).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @New TABLE (Id bigint, PartnerId int, ItemVariantId int NULL, DeclaredDays smallint, ActualDays decimal(9,2));
    INSERT INTO purch.LeadTimeProposal (CompanyId, PartnerId, DeclaredDays, ActualDays, ProposedDays)
    OUTPUT inserted.Id, inserted.PartnerId, inserted.ItemVariantId, inserted.DeclaredDays, inserted.ActualDays INTO @New
    SELECT @CompanyId, a.PartnerId, t.LeadTimeDays, a.Actual, CAST(ROUND(a.Actual, 0) AS smallint)
    FROM (SELECT PartnerId, CONVERT(decimal(9,2), SUM(LeadTimeDaysWeighted) / SUM(LeadTimeValueRon)) AS Actual
          FROM purch.SupplierPerformanceMonth
          WHERE CompanyId = @CompanyId AND [Month] >= DATEFROMPARTS(YEAR(@Since), MONTH(@Since), 1)
          GROUP BY PartnerId HAVING SUM(LeadTimeValueRon) > 0) AS a
    JOIN purch.SupplierTerms AS t ON t.CompanyId = @CompanyId AND t.PartnerId = a.PartnerId
    WHERE ABS(a.Actual - t.LeadTimeDays) > @Threshold AND CAST(ROUND(a.Actual, 0) AS smallint) <> t.LeadTimeDays
      AND NOT EXISTS (SELECT 1 FROM purch.LeadTimeProposal AS x WHERE x.CompanyId = @CompanyId AND x.PartnerId = a.PartnerId AND x.[Status] = 1 AND x.ItemVariantId IS NULL)
      AND NOT EXISTS (SELECT 1 FROM (SELECT TOP (1) x.[Status], x.DeclaredDays, x.ProposedDays FROM purch.LeadTimeProposal AS x
                                     WHERE x.CompanyId = @CompanyId AND x.PartnerId = a.PartnerId AND x.ItemVariantId IS NULL ORDER BY x.Id DESC) AS l
                      WHERE l.[Status] = 3 AND l.DeclaredDays = t.LeadTimeDays AND l.ProposedDays = CAST(ROUND(a.Actual, 0) AS smallint));

    INSERT INTO purch.LeadTimeProposal (CompanyId, PartnerId, ItemVariantId, DeclaredDays, ActualDays, ProposedDays)
    OUTPUT inserted.Id, inserted.PartnerId, inserted.ItemVariantId, inserted.DeclaredDays, inserted.ActualDays INTO @New
    SELECT @CompanyId, a.PartnerId, a.ItemVariantId, d.LeadTimeDays, a.Actual, CAST(ROUND(a.Actual, 0) AS smallint)
    FROM (SELECT g.PartnerId, gl.ItemVariantId,
                 CONVERT(decimal(9,2), SUM(DATEDIFF(day, CAST(o.SentAt AT TIME ZONE N'UTC' AT TIME ZONE N'GTB Standard Time' AS date), g.ReceiptDate) * gl.NetAmountRon)
                     / SUM(gl.NetAmountRon)) AS Actual
          FROM purch.GoodsReceipt AS g
          JOIN purch.GoodsReceiptLine AS gl ON gl.ReceiptId = g.Id
          CROSS APPLY (SELECT TOP (1) po.SentAt FROM core.DocumentLink AS k JOIN purch.PurchaseOrderLine AS pl ON pl.Id = k.SourceLineId
                       JOIN purch.PurchaseOrder AS po ON po.Id = pl.OrderId
                       WHERE k.DestDocumentType = 'Purchasing.GoodsReceipt' AND k.DestLineId = gl.Id AND k.SourceDocumentType = 'Purchasing.PurchaseOrder'
                         AND k.ConsumptionGroup = 'RECEIVE' AND k.State = 2 AND po.SentAt IS NOT NULL) AS o
          WHERE g.CompanyId = @CompanyId AND g.[Status] = 3 AND g.IsReversal = 0 AND g.ReceiptDate >= @Since AND gl.NetAmountRon > 0
          GROUP BY g.PartnerId, gl.ItemVariantId) AS a
    CROSS APPLY (SELECT TOP (1) si.LeadTimeDays FROM purch.SupplierItem AS si
                 WHERE si.PartnerId = a.PartnerId AND si.ItemVariantId = a.ItemVariantId AND si.CompanyKey IN (0, @CompanyId) AND si.IsActive = 1
                   AND si.LeadTimeDays IS NOT NULL
                 ORDER BY si.CompanyKey DESC, si.IsPreferred DESC, si.Id) AS d
    WHERE ABS(a.Actual - d.LeadTimeDays) > @Threshold AND CAST(ROUND(a.Actual, 0) AS smallint) <> d.LeadTimeDays
      AND NOT EXISTS (SELECT 1 FROM purch.LeadTimeProposal AS x WHERE x.CompanyId = @CompanyId AND x.PartnerId = a.PartnerId AND x.[Status] = 1
                      AND x.ItemVariantId = a.ItemVariantId)
      AND NOT EXISTS (SELECT 1 FROM (SELECT TOP (1) x.[Status], x.DeclaredDays, x.ProposedDays FROM purch.LeadTimeProposal AS x
                                     WHERE x.CompanyId = @CompanyId AND x.PartnerId = a.PartnerId AND x.ItemVariantId = a.ItemVariantId ORDER BY x.Id DESC) AS l
                      WHERE l.[Status] = 3 AND l.DeclaredDays = d.LeadTimeDays AND l.ProposedDays = CAST(ROUND(a.Actual, 0) AS smallint));

    SELECT Id, PartnerId, ItemVariantId, DeclaredDays, ActualDays FROM @New;
END;
GO
