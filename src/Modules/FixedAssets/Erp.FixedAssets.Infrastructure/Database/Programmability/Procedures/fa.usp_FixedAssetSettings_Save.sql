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

    DECLARE @WasIfrs bit = (SELECT IfrsBookEnabled FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId);


    UPDATE fa.FixedAssetSettings
    SET IfrsBookEnabled = @IfrsBookEnabled,
        IfrsEnabledAt = CASE WHEN @IfrsBookEnabled = 1 AND IfrsEnabledAt IS NULL THEN CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date) ELSE IfrsEnabledAt END,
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

    -- Activarea regimului IFRS (M1 4.5; plan 5.3, punctul 8, D8): fisele existente (intrate, in functiune, conservate, amortizate integral), fara rand
    -- IFRS, primesc regimul IFRS copiat din BOOK: randul fa.AssetBook, planul curent de amortizare si jurnalul valorilor (copiere de deschidere, aceleasi
    -- documente). Diferentele IFRS se ajusteaza apoi prin documentele M4 pe regimul IFRS. Planul de conturi IFRS (C1) nu e cerut: IFRS nu se conteaza.
    IF @IfrsBookEnabled = 1 AND @WasIfrs = 0
    BEGIN
        DECLARE @Copied TABLE (BookId bigint NOT NULL PRIMARY KEY, IfrsBookId bigint NOT NULL, AssetId bigint NOT NULL);

        MERGE fa.AssetBook AS t
        USING (SELECT b.Id, b.AssetId, b.DepreciationProfileId, b.UsefulLifeMonths, b.LifeReasonId, b.PriorDepreciationMonths, b.PriorAccumulatedDepreciation,
                      b.DepreciationStart, b.DepreciationEnd, b.UnitsTotal, b.SalvageValue, b.IsSuspended, b.OpeningGrossValue, b.OpeningImpairment,
                      b.OpeningRevaluationReserve, b.SuspendedFrom
               FROM fa.AssetBook AS b
               JOIN fa.Asset AS a ON a.Id = b.AssetId AND a.CompanyId = @CompanyId
               WHERE b.BookCode = 'BOOK' AND a.Status IN (1, 2, 3, 4)
                 AND NOT EXISTS (SELECT 1 FROM fa.AssetBook AS i WHERE i.AssetId = b.AssetId AND i.BookCode = 'IFRS')) AS s
        ON 1 = 0
        WHEN NOT MATCHED THEN
            INSERT (AssetId, BookCode, DepreciationProfileId, UsefulLifeMonths, LifeReasonId, PriorDepreciationMonths, PriorAccumulatedDepreciation,
                    DepreciationStart, DepreciationEnd, UnitsTotal, SalvageValue, IsSuspended, OpeningGrossValue, OpeningImpairment, OpeningRevaluationReserve,
                    SuspendedFrom, CreatedBy)
            VALUES (s.AssetId, 'IFRS', s.DepreciationProfileId, s.UsefulLifeMonths, s.LifeReasonId, s.PriorDepreciationMonths, s.PriorAccumulatedDepreciation,
                    s.DepreciationStart, s.DepreciationEnd, s.UnitsTotal, s.SalvageValue, s.IsSuspended, s.OpeningGrossValue, s.OpeningImpairment,
                    s.OpeningRevaluationReserve, s.SuspendedFrom, @UserId)
        OUTPUT s.Id, inserted.Id, s.AssetId INTO @Copied (BookId, IfrsBookId, AssetId);

        INSERT INTO fa.DepreciationSchedule (AssetBookId, PeriodMonth, MonthNo, PlanVersion, IsCurrent, OpeningNet, Amount, ClosingNet, MethodPhase, IsSuspended,
                                             Units, SourceDocumentType, SourceDocumentId, CreatedBy)
        SELECT c.IfrsBookId, d.PeriodMonth, d.MonthNo, d.PlanVersion, d.IsCurrent, d.OpeningNet, d.Amount, d.ClosingNet, d.MethodPhase, d.IsSuspended,
               d.Units, d.SourceDocumentType, d.SourceDocumentId, @UserId
        FROM fa.DepreciationSchedule AS d
        JOIN @Copied AS c ON c.BookId = d.AssetBookId
        WHERE d.IsCurrent = 1;

        INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, UnitsDelta,
                                    MonthsDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
        SELECT g.AssetId, 'IFRS', g.PeriodDate, g.MovementType, g.GrossDelta, g.DepreciationDelta, g.ImpairmentDelta, g.ReserveDelta, g.UnitsDelta,
               g.MonthsDelta, g.DocumentType, g.DocumentId, g.DocumentLineId, @UserId
        FROM fa.AssetLedger AS g
        JOIN @Copied AS c ON c.AssetId = g.AssetId
        WHERE g.BookCode = 'BOOK';
    END;

    SELECT RowVersion FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId;
END;
