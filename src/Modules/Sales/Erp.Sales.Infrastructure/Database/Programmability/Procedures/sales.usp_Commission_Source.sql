CREATE OR ALTER PROCEDURE sales.usp_Commission_Source
    @CompanyId int,
    @Year      smallint,
    @Month     tinyint,
    @AgentId   int = NULL
AS
BEGIN
    -- Datele de calcul ale extraselor de comision ale unei luni (02.03, V7 3.4, regula 5): agentii cu schema valabila in luna (cu tinta de vanzare neta si
    -- realizatul lunii), facturile lor cu vanzarea neta, marja si partea incasata in luna (fara grupele excluse; incasarile mai tarzii de LateCollectionDays
    -- dupa scadenta nu conteaza), si pragurile schemelor. La baza 3 (facturat) intra facturile lunii, fara conditia incasarii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @From date = DATEFROMPARTS(@Year, @Month, 1);
    DECLARE @To date = EOMONTH(@From);

    DECLARE @A TABLE (AgentId int NOT NULL PRIMARY KEY, SchemeId int NOT NULL, Basis tinyint NOT NULL, LateDays smallint NOT NULL);
    INSERT INTO @A
    SELECT a.Id, s.Id, s.Basis, s.LateCollectionDays
    FROM sales.SalesAgent AS a JOIN sales.CommissionScheme AS s ON s.Id = a.CommissionSchemeId
    WHERE a.CompanyId = @CompanyId AND s.IsActive = 1 AND s.ValidFrom <= @To AND (s.ValidTo IS NULL OR s.ValidTo >= @From) AND (@AgentId IS NULL OR a.Id = @AgentId);

    SELECT a.AgentId, ag.Name AS AgentName, ag.UserId AS AgentUserId, s.Id AS SchemeId, s.Code AS SchemeCode, s.Basis, s.RatePct, s.TargetBonusPct, s.TargetBonusBasis,
           (SELECT TOP (1) t.TargetValue FROM sales.SalesTarget AS t
            WHERE t.CompanyId = @CompanyId AND t.[Year] = @Year AND t.[Month] = @Month AND t.Dimension = 1 AND t.DimensionId = a.AgentId AND t.Measure = 1) AS TargetValue,
           ISNULL(m.Net, 0) AS MonthNetRon, ISNULL(m.Margin, 0) AS MonthMarginRon
    FROM @A AS a JOIN sales.SalesAgent AS ag ON ag.Id = a.AgentId JOIN sales.CommissionScheme AS s ON s.Id = a.SchemeId
    OUTER APPLY (SELECT SUM(f.NetAmountRon) AS Net, SUM(f.MarginAmountRon) AS Margin FROM sales.SalesFactLine AS f
                 WHERE f.CompanyId = @CompanyId AND f.AgentId = a.AgentId AND f.PeriodMonth = @From) AS m
    ORDER BY ag.Name;

    SELECT a.AgentId, f.InvoiceId, MAX(i.Number) AS InvoiceNumber, MAX(i.DocDate) AS DocDate, MAX(p.Name) AS PartnerName,
           SUM(f.NetAmountRon) AS NetAmountRon, SUM(f.MarginAmountRon) AS MarginAmountRon,
           SUM(CASE WHEN a.Basis = 3 THEN f.NetAmountRon ELSE ISNULL(c.Collected, 0) END) AS CollectedRon
    FROM @A AS a
    JOIN sales.SalesFactLine AS f ON f.AgentId = a.AgentId AND f.CompanyId = @CompanyId
    JOIN sales.SalesInvoice AS i ON i.Id = f.InvoiceId
    JOIN core.Partner AS p ON p.Id = i.PartnerId
    OUTER APPLY (SELECT SUM(x.AmountRon) AS Collected FROM sales.SalesFactCollection AS x
                 WHERE x.FactLineId = f.Id AND x.CollectedOn BETWEEN @From AND @To
                   AND (a.LateDays = 0 OR i.IsReversal = 1 OR x.CollectedOn <= DATEADD(DAY, a.LateDays, i.DueDate))) AS c
    WHERE (f.ItemGroupId IS NULL OR NOT EXISTS (SELECT 1 FROM sales.CommissionSchemeExcludedGroup AS e WHERE e.SchemeId = a.SchemeId AND e.ItemGroupId = f.ItemGroupId))
      AND ((a.Basis = 3 AND f.PeriodMonth = @From) OR (a.Basis <> 3 AND c.Collected IS NOT NULL AND c.Collected <> 0))
    GROUP BY a.AgentId, f.InvoiceId
    ORDER BY a.AgentId, MAX(i.DocDate), f.InvoiceId;

    SELECT t.SchemeId, t.FromAchievementPct, t.RatePct
    FROM sales.CommissionTier AS t WHERE t.SchemeId IN (SELECT SchemeId FROM @A) ORDER BY t.SchemeId, t.FromAchievementPct;
END;
GO
