CREATE OR ALTER PROCEDURE purch.usp_SupplierEvaluationCampaign_Create
    @CompanyId  int,
    @Name       nvarchar(200),
    @PeriodFrom date,
    @PeriodTo   date,
    @UserId     int
AS
BEGIN
    -- Campania de evaluare (02.04 A7 3.3, 4.2 pasul 1): randul campaniei (lansata) si furnizorii eligibili: cheltuiala pe perioada (din instantaneele lunare) de
    -- cel putin EvaluationMinSpendRon, plus furnizorii critici, fara o evaluare activa pe aceeasi perioada.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @MinSpend decimal(19,4) = ISNULL((SELECT EvaluationMinSpendRon FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId), 10000);
    INSERT INTO purch.SupplierEvaluationCampaign (CompanyId, Code, Name, PeriodFrom, PeriodTo, [Status], LaunchedAt, CreatedBy)
    VALUES (@CompanyId, CONCAT(N'EV-', FORMAT(@PeriodTo, 'yyyyMM'), N'-', (SELECT COUNT(*) + 1 FROM purch.SupplierEvaluationCampaign WHERE CompanyId = @CompanyId)),
        @Name, @PeriodFrom, @PeriodTo, 2, SYSUTCDATETIME(), @UserId);
    SELECT CAST(SCOPE_IDENTITY() AS int) AS CampaignId;

    SELECT t.PartnerId
    FROM purch.SupplierTerms AS t
    JOIN core.Partner AS p ON p.Id = t.PartnerId AND p.IsActive = 1 AND p.IsSupplier = 1
    OUTER APPLY (SELECT SUM(m.InvoicedNetRon) AS Spend FROM purch.SupplierPerformanceMonth AS m
                 WHERE m.CompanyId = @CompanyId AND m.PartnerId = t.PartnerId AND m.[Month] BETWEEN DATEFROMPARTS(YEAR(@PeriodFrom), MONTH(@PeriodFrom), 1) AND @PeriodTo) AS s
    WHERE t.CompanyId = @CompanyId AND (ISNULL(s.Spend, 0) >= @MinSpend OR t.IsCritical = 1)
      AND NOT EXISTS (SELECT 1 FROM purch.SupplierEvaluation AS e WHERE e.CompanyId = @CompanyId AND e.PartnerId = t.PartnerId AND e.PeriodFrom = @PeriodFrom
                      AND e.PeriodTo = @PeriodTo AND e.[Status] IN (1, 2, 3));
END;
GO
