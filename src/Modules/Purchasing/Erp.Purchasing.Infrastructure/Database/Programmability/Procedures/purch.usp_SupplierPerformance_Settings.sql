CREATE OR ALTER PROCEDURE purch.usp_SupplierPerformance_Settings
    @CompanyId int
AS
BEGIN
    -- Setarile scorului (02.04 A7 3.6); firma fara setari primeste valorile implicite.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ISNULL(MAX(ScoreWeightDelivery), 40) AS WeightDelivery, ISNULL(MAX(ScoreWeightQuality), 30) AS WeightQuality, ISNULL(MAX(ScoreWeightPrice), 15) AS WeightPrice,
           ISNULL(MAX(ScoreWeightInvoicing), 10) AS WeightInvoicing, ISNULL(MAX(ScoreWeightResponsiveness), 5) AS WeightResponsiveness,
           ISNULL(MAX(ClassAMin), 85) AS ClassAMin, ISNULL(MAX(ClassBMin), 70) AS ClassBMin, ISNULL(MAX(MinDeliveriesForScore), 5) AS MinDeliveries,
           ISNULL(MAX(LeadTimeProposalDays), 1) AS LeadTimeProposalDays
    FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId;
END;
GO
