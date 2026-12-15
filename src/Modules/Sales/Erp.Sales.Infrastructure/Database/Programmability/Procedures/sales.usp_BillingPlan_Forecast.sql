CREATE OR ALTER PROCEDURE sales.usp_BillingPlan_Forecast
    @CompanyId int
AS
BEGIN
    -- Planurile active cu perioade de facturat (02.03, V5 6, IBillingPlanForecast): antetul cu programarea si liniile cu cota de TVA. Perioadele viitoare
    -- si valorile lor le calculeaza aplicatia (calendarul planului, prorata, indexarea cu procent fix).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT b.Id, b.Number, b.PartnerId, b.CurrencyCode, b.Frequency, b.IntervalCount, b.BillingDay, b.BillingMode, b.EndDate, b.NextPeriodStart,
           b.Indexation, b.IndexationPct, b.NextIndexationDate, ISNULL(b.PaymentTermDays, 0) AS PaymentTermDays
    FROM sales.BillingPlan AS b
    WHERE b.CompanyId = @CompanyId AND b.[Status] = 3 AND b.NextPeriodStart IS NOT NULL AND b.NextBillingDate IS NOT NULL
    ORDER BY b.Id;

    SELECT l.PlanId, l.Qty, l.UnitPrice, r.[Percent] AS VatPercent, l.ValidFrom, l.ValidTo
    FROM sales.BillingPlanLine AS l
    JOIN sales.BillingPlan AS b ON b.Id = l.PlanId
    JOIN core.VatRate AS r ON r.Id = l.VatRateId
    WHERE b.CompanyId = @CompanyId AND b.[Status] = 3 AND b.NextPeriodStart IS NOT NULL AND b.NextBillingDate IS NOT NULL
    ORDER BY l.PlanId, l.[LineNo];
END;
