CREATE OR ALTER PROCEDURE fa.usp_DepreciationRun_Reverse
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8),
    @Reason      nvarchar(500)
AS
BEGIN
    -- Stornarea fisei AML validate (02.15 M3 3.4; pasul M3.5), in tranzactia aplicatiei (luna deschisa o verifica aplicatia, 65253): fara luna
    -- ulterioara validata si fara iesire validata dupa el pe fisele lui (65253); randurile DEPRECIATION ale documentului se inverseaza in jurnal (aceeasi luna, semn opus), fisele trecute de el in
    -- starea 4 revin in functiune. Data stornarii e data contabila a documentului. Intoarce RowVersion; ciorna noua o genereaza aplicatia.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @PeriodMonth date, @AccountingDate date;
    SELECT @Status = Status, @Current = RowVersion, @PeriodMonth = PeriodMonth, @AccountingDate = AccountingDate
    FROM fa.DepreciationRun WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Fișa de amortizare nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 65261, N'Se stornează numai fișa de amortizare validată.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Fișa de amortizare a fost modificată între timp; reîncărcați documentul.', 1;
    IF EXISTS (SELECT 1 FROM fa.DepreciationRun WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND Status = 3 AND PeriodMonth > @PeriodMonth)
        THROW 65253, N'O lună ulterioară are amortizarea validată; stornați întâi luna aceea.', 1;
    -- Iesirile (M5.1) validate dupa document, pe fise din el: valorile la iesire contin amortizarea lunii.
    IF EXISTS (SELECT 1
               FROM fa.AssetDisposalLine AS dl
               JOIN fa.AssetDisposal AS d ON d.Id = dl.AssetDisposalId
               JOIN fa.DepreciationRun AS r ON r.Id = @Id
               WHERE dl.IsPosted = 1 AND d.ValidatedAt > r.ValidatedAt
                 AND EXISTS (SELECT 1 FROM fa.DepreciationRunLine AS rl WHERE rl.DepreciationRunId = @Id AND rl.AssetId = dl.AssetId))
        THROW 65253, N'O fișă a documentului a ieșit după validarea lui; stornați întâi ieșirea.', 1;

    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, UnitsDelta, MonthsDelta, DocumentType, DocumentId,
        DocumentLineId, CreatedBy)
    SELECT g.AssetId, g.BookCode, g.PeriodDate, 'DEPRECIATION', -g.DepreciationDelta, -g.UnitsDelta, -g.MonthsDelta, g.DocumentType, g.DocumentId,
           g.DocumentLineId, @UserId
    FROM fa.AssetLedger AS g
    WHERE g.DocumentType = 'FixedAssets.DepreciationRun' AND g.DocumentId = @Id AND g.MovementType = 'DEPRECIATION';

    -- Transferul surplusului (M4.4) revine in rezerva.
    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, ReserveDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
    SELECT g.AssetId, g.BookCode, g.PeriodDate, 'REVALUATION_TRANSFER', -g.ReserveDelta, g.DocumentType, g.DocumentId, g.DocumentLineId, @UserId
    FROM fa.AssetLedger AS g
    WHERE g.DocumentType = 'FixedAssets.DepreciationRun' AND g.DocumentId = @Id AND g.MovementType = 'REVALUATION_TRANSFER';

    UPDATE a
    SET Status = 2, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    WHERE a.CompanyId = @CompanyId AND a.Status = 4
      AND EXISTS (SELECT 1 FROM fa.DepreciationRunLine AS l WHERE l.DepreciationRunId = @Id AND l.AssetId = a.Id AND l.IsLastMonth = 1);

    UPDATE fa.DepreciationRun
    SET Status = 8, ReversalDate = @AccountingDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT RowVersion FROM fa.DepreciationRun WHERE Id = @Id;
END;
