CREATE OR ALTER PROCEDURE fa.usp_FixedAssetSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile de mijloace fixe ale firmei (02.15 M1 3.11, ecranul m1-05); niciun rand daca modulul nu e activat pe firma.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT IfrsBookEnabled, IntakeFromInvoiceMode, AutoCommissionOnIntake, DepreciationRunDay, DepreciationByCostCenter, DepreciationPostingDetail,
           ConservationSuspendsBook, ConservationSuspendsTax, RevaluationMethod, RevaluationSurplusTransfer, BelowThresholdPolicy, InUseTracking,
           AutoInUseFromStockIssue, InUseIndividualNumbers, RequireApprovalKinds, ComponentDefault, CountRequiresScan, IfrsEnabledAt, RowVersion,
           CapitalizeBorrowingCostsInBook, PlacementAccountAnalytics, CustodyAccountAnalytics, InUsePersonAnalytics, OpeningRequiresBalance,
           RevaluationPolicyText, ContributionReserveTaxable, LabelLinkBaseUrl
    FROM fa.FixedAssetSettings
    WHERE CompanyId = @CompanyId;
END;
