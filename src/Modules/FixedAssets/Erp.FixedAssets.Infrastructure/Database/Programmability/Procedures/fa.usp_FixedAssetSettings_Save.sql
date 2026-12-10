CREATE OR ALTER PROCEDURE fa.usp_FixedAssetSettings_Save
    @CompanyId                  int,
    @IfrsBookEnabled            bit,
    @IntakeFromInvoiceMode      tinyint,
    @AutoCommissionOnIntake     bit,
    @DepreciationRunDay         tinyint,
    @DepreciationByCostCenter   bit,
    @DepreciationPostingDetail  tinyint,
    @ConservationSuspendsBook   bit,
    @ConservationSuspendsTax    bit,
    @RevaluationMethod          tinyint,
    @RevaluationSurplusTransfer tinyint,
    @BelowThresholdPolicy       tinyint,
    @InUseTracking              tinyint,
    @AutoInUseFromStockIssue    bit,
    @InUseIndividualNumbers     bit,
    @RequireApprovalKinds       varchar(100),
    @ComponentDefault           tinyint,
    @CountRequiresScan          bit,
    @RowVersion                 binary(8),
    @UserId                     int,
    @CapitalizeBorrowingCostsInBook bit,
    @PlacementAccountAnalytics  tinyint = NULL,
    @CustodyAccountAnalytics    bit = NULL
AS
BEGIN
    -- Salvarea setarilor firmei (02.15 M1 3.11). IfrsEnabledAt se pune la prima activare a regimului IFRS si se pastreaza (4.5).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current binary(8);
    SELECT @Current = RowVersion FROM fa.FixedAssetSettings WITH (UPDLOCK, ROWLOCK) WHERE CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 65015, N'Firma nu are setări de mijloace fixe.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Setările au fost modificate de alt utilizator.', 1;

    UPDATE fa.FixedAssetSettings
    SET IfrsBookEnabled = @IfrsBookEnabled,
        IfrsEnabledAt = CASE WHEN @IfrsBookEnabled = 1 AND IfrsEnabledAt IS NULL THEN CAST(SYSUTCDATETIME() AS date) ELSE IfrsEnabledAt END,
        IntakeFromInvoiceMode = @IntakeFromInvoiceMode, AutoCommissionOnIntake = @AutoCommissionOnIntake, DepreciationRunDay = @DepreciationRunDay,
        DepreciationByCostCenter = @DepreciationByCostCenter, DepreciationPostingDetail = @DepreciationPostingDetail,
        ConservationSuspendsBook = @ConservationSuspendsBook, ConservationSuspendsTax = @ConservationSuspendsTax, RevaluationMethod = @RevaluationMethod,
        RevaluationSurplusTransfer = @RevaluationSurplusTransfer, BelowThresholdPolicy = @BelowThresholdPolicy, InUseTracking = @InUseTracking,
        AutoInUseFromStockIssue = @AutoInUseFromStockIssue, InUseIndividualNumbers = @InUseIndividualNumbers,
        RequireApprovalKinds = @RequireApprovalKinds, ComponentDefault = @ComponentDefault, CountRequiresScan = @CountRequiresScan,
        CapitalizeBorrowingCostsInBook = @CapitalizeBorrowingCostsInBook,
        -- Analiticele pe loc si gestiune (M4.1b); NULL = neschimbate.
        PlacementAccountAnalytics = ISNULL(@PlacementAccountAnalytics, PlacementAccountAnalytics),
        CustodyAccountAnalytics = ISNULL(@CustodyAccountAnalytics, CustodyAccountAnalytics),
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId;

    SELECT RowVersion FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId;
END;
