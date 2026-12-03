CREATE OR ALTER PROCEDURE purch.usp_LeadTimeProposal_Refresh
    @CompanyId int,
    @Since     date,
    @Threshold decimal(9,4)
AS
BEGIN
    -- Propunerile de termen de livrare (02.04 A7 3.2): termenul real pe ultimele 6 luni (media zilelor ponderata cu valoarea) fata de SupplierTerms.LeadTimeDays;
    -- diferenta peste prag produce o propunere deschisa (una pe furnizor). Intoarce propunerile create acum.
    SET NOCOUNT ON;

    DECLARE @New TABLE (Id bigint, PartnerId int, DeclaredDays smallint, ActualDays decimal(9,2));
    INSERT INTO purch.LeadTimeProposal (CompanyId, PartnerId, DeclaredDays, ActualDays, ProposedDays)
    OUTPUT inserted.Id, inserted.PartnerId, inserted.DeclaredDays, inserted.ActualDays INTO @New
    SELECT @CompanyId, a.PartnerId, t.LeadTimeDays, a.Actual, CAST(ROUND(a.Actual, 0) AS smallint)
    FROM (SELECT PartnerId, CONVERT(decimal(9,2), SUM(LeadTimeDaysWeighted) / SUM(LeadTimeValueRon)) AS Actual
          FROM purch.SupplierPerformanceMonth
          WHERE CompanyId = @CompanyId AND [Month] >= DATEFROMPARTS(YEAR(@Since), MONTH(@Since), 1)
          GROUP BY PartnerId HAVING SUM(LeadTimeValueRon) > 0) AS a
    JOIN purch.SupplierTerms AS t ON t.CompanyId = @CompanyId AND t.PartnerId = a.PartnerId
    WHERE ABS(a.Actual - t.LeadTimeDays) > @Threshold AND CAST(ROUND(a.Actual, 0) AS smallint) <> t.LeadTimeDays
      AND NOT EXISTS (SELECT 1 FROM purch.LeadTimeProposal AS x WHERE x.CompanyId = @CompanyId AND x.PartnerId = a.PartnerId AND x.[Status] = 1 AND x.ItemVariantId IS NULL);

    SELECT Id, PartnerId, DeclaredDays, ActualDays FROM @New;
END;
GO
