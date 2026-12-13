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
    @CustodyAccountAnalytics    bit = NULL,
    @InUsePersonAnalytics       bit = NULL,
    @OpeningRequiresBalance     bit = NULL,
    @RevaluationPolicyText      nvarchar(2000) = NULL,
    @ContributionReserveTaxable bit = NULL,
    @LabelLinkBaseUrl           nvarchar(300) = NULL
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

    -- Dezactivarea regimului IFRS (M1 4.5, pasul M4.9): refuzata cat timp un document are efect net numai pe IFRS pe o fisa (fara randuri BOOK in
    -- acelasi document pentru aceeasi fisa), de exemplu o depreciere IFRS sau o reevaluare numai pe IFRS (65009).
    IF @IfrsBookEnabled = 0 AND EXISTS (SELECT 1 FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId AND IfrsBookEnabled = 1)
       AND EXISTS (SELECT 1
                   FROM fa.AssetLedger AS g
                   JOIN fa.Asset AS a ON a.Id = g.AssetId AND a.CompanyId = @CompanyId
                   WHERE g.BookCode = 'IFRS'
                     AND NOT EXISTS (SELECT 1 FROM fa.AssetLedger AS b WHERE b.AssetId = g.AssetId AND b.BookCode = 'BOOK'
                                     AND b.DocumentType = g.DocumentType AND b.DocumentId = g.DocumentId)
                   GROUP BY g.AssetId, g.DocumentType, g.DocumentId
                   HAVING SUM(g.GrossDelta) <> 0 OR SUM(g.DepreciationDelta) <> 0 OR SUM(g.ImpairmentDelta) <> 0 OR SUM(g.ReserveDelta) <> 0)
        THROW 65009, N'Regimul IFRS are documente cu efect numai pe IFRS; nu se mai dezactivează (rămâne activ, ascuns din formularele noi).', 1;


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
        -- Analiticul pe persoana al lui 8035 (M6.1); NULL = neschimbat.
        InUsePersonAnalytics = ISNULL(@InUsePersonAnalytics, InUsePersonAnalytics),
        -- Preluarea initiala validata numai la egalitatea cu balanta de deschidere (M2 7, 65105); NULL = neschimbat.
        OpeningRequiresBalance = ISNULL(@OpeningRequiresBalance, OpeningRequiresBalance),
        -- Textul politicii contabile din procesul-verbal de reevaluare (raspunsul 6); NULL = neschimbat, gol = sters.
        RevaluationPolicyText = CASE WHEN @RevaluationPolicyText IS NULL THEN RevaluationPolicyText
                                     ELSE NULLIF(TRIM(@RevaluationPolicyText), N'') END,
        -- Rezerva din reevaluare impozabila la aportul simplu (plan 5.4, citirea A); NULL = neschimbat.
        ContributionReserveTaxable = ISNULL(@ContributionReserveTaxable, ContributionReserveTaxable),
        -- Adresa aplicatiei pentru linkul din QR (plan 5.3, punctul 9); NULL = neschimbata, gol = stearsa.
        LabelLinkBaseUrl = CASE WHEN @LabelLinkBaseUrl IS NULL THEN LabelLinkBaseUrl ELSE NULLIF(TRIM(@LabelLinkBaseUrl), N'') END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId;

    SELECT RowVersion FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId;
END;
