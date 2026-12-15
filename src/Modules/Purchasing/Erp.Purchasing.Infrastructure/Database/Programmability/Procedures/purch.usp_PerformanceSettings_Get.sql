CREATE OR ALTER PROCEDURE purch.usp_PerformanceSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile performantei si ale evaluarii furnizorilor (02.04 A7 3.6); firma fara rand primeste valorile implicite, cu RowVersion zero. RowVersion e a randului
    -- de setari, comuna cu usp_PurchaseSettings_Save si usp_ReceiptSettings_Save.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ISNULL(s.OtdEarlyDays, 2) AS OtdEarlyDays, ISNULL(s.OtdLateDays, 0) AS OtdLateDays, ISNULL(s.CompleteTolerancePct, 2) AS CompleteTolerancePct,
           ISNULL(s.ScoreWeightDelivery, 40) AS ScoreWeightDelivery, ISNULL(s.ScoreWeightQuality, 30) AS ScoreWeightQuality, ISNULL(s.ScoreWeightPrice, 15) AS ScoreWeightPrice,
           ISNULL(s.ScoreWeightInvoicing, 10) AS ScoreWeightInvoicing, ISNULL(s.ScoreWeightResponsiveness, 5) AS ScoreWeightResponsiveness,
           ISNULL(s.ClassAMin, 85) AS ClassAMin, ISNULL(s.ClassBMin, 70) AS ClassBMin, ISNULL(s.MinDeliveriesForScore, 5) AS MinDeliveriesForScore,
           ISNULL(s.LeadTimeProposalDays, 1) AS LeadTimeProposalDays, ISNULL(s.EvaluationFrequencyMonths, 12) AS EvaluationFrequencyMonths,
           ISNULL(s.EvaluationMinSpendRon, 10000) AS EvaluationMinSpendRon, ISNULL(s.AutoWeightPct, 80) AS AutoWeightPct, ISNULL(s.BuyerDataScope, 0) AS BuyerDataScope,
           ISNULL(s.SingleSourceSharePct, 80) AS SingleSourceSharePct, ISNULL(s.RowVersion, CAST(0 AS binary(8))) AS RowVersion
    FROM (SELECT 1 AS One) AS x
    LEFT JOIN purch.PurchaseSettings AS s ON s.CompanyId = @CompanyId;
END;
GO
