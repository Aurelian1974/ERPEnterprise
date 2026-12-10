CREATE OR ALTER PROCEDURE fa.usp_DepreciationRun_Validate
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8),
    @Number      nvarchar(30)
AS
BEGIN
    -- Validarea fisei AML (02.15 M3 3.2; pasul M3.5), in tranzactia aplicatiei (perioada deschisa si numarul le verifica/da aplicatia):
    -- luna anterioara validata (65251), fara exceptii blocante (65252); scrie randurile DEPRECIATION in fa.AssetLedger pe toate regimurile (luna
    -- planului, deci recuperarea pe luna ei; unitatile si luna de functionare), trece in starea 4 fisele terminate pe toate regimurile.
    -- Intoarce RowVersion si fisele amortizate complet (MijlocFixAmortizatComplet).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @PeriodMonth date;
    SELECT @Status = Status, @Current = RowVersion, @PeriodMonth = PeriodMonth
    FROM fa.DepreciationRun WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Fișa de amortizare nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65260, N'Se validează numai ciorna fișei de amortizare.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Fișa de amortizare a fost modificată între timp; reîncărcați documentul.', 1;

    -- Lunile se valideaza in ordine: dupa prima luna validata a firmei, luna anterioara trebuie sa fie validata; o luna mai veche decat una validata nu.
    IF EXISTS (SELECT 1 FROM fa.DepreciationRun WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND Status = 3 AND PeriodMonth > @PeriodMonth)
        THROW 65251, N'O lună ulterioară are amortizarea validată; corecția lunii merge ca recuperare în prima lună deschisă.', 1;
    IF EXISTS (SELECT 1 FROM fa.DepreciationRun WHERE CompanyId = @CompanyId AND Status = 3 AND PeriodMonth < @PeriodMonth)
       AND NOT EXISTS (SELECT 1 FROM fa.DepreciationRun WHERE CompanyId = @CompanyId AND Status = 3 AND PeriodMonth = DATEADD(MONTH, -1, @PeriodMonth))
        THROW 65251, N'Amortizarea lunii anterioare nu este validată; validați lunile în ordine.', 1;

    IF EXISTS (SELECT 1 FROM fa.DepreciationRunException WHERE DepreciationRunId = @Id AND IsBlocking = 1)
        THROW 65252, N'Fișe fără centru de cost la sfârșitul lunii; completați amplasarea și regenerați ciorna.', 1;

    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, UnitsDelta, MonthsDelta, DocumentType, DocumentId,
        DocumentLineId, CreatedBy)
    SELECT l.AssetId, l.BookCode, l.PlanMonth, 'DEPRECIATION', l.Amount, ISNULL(l.Units, 0), 1, 'FixedAssets.DepreciationRun', @Id, l.Id, @UserId
    FROM fa.DepreciationRunLine AS l
    WHERE l.DepreciationRunId = @Id AND l.LineKind IN ('REGULAR', 'CATCH_UP');

    -- Transferul surplusului din reevaluare (M4.4): rezerva scade cu suma liniei (BOOK: 105 = 1175; TAX: rezerva devenita impozabila).
    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, ReserveDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
    SELECT l.AssetId, l.BookCode, l.PlanMonth, 'REVALUATION_TRANSFER', -l.Amount, 'FixedAssets.DepreciationRun', @Id, l.Id, @UserId
    FROM fa.DepreciationRunLine AS l
    WHERE l.DepreciationRunId = @Id AND l.LineKind = 'SURPLUS_TRANSFER';

    -- Fisa e amortizata complet cand un regim si-a incheiat planul in aceasta luna si niciun regim nu mai are rate dupa ea.
    DECLARE @Completed TABLE (AssetId bigint NOT NULL PRIMARY KEY);
    UPDATE a
    SET Status = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    OUTPUT inserted.Id INTO @Completed (AssetId)
    FROM fa.Asset AS a
    WHERE a.CompanyId = @CompanyId AND a.Status = 2
      AND EXISTS (SELECT 1 FROM fa.DepreciationRunLine AS l WHERE l.DepreciationRunId = @Id AND l.AssetId = a.Id AND l.IsLastMonth = 1)
      AND NOT EXISTS (
          SELECT 1
          FROM fa.AssetBook AS b
          JOIN fa.DepreciationSchedule AS s ON s.AssetBookId = b.Id AND s.IsCurrent = 1
          WHERE b.AssetId = a.Id AND s.PeriodMonth > @PeriodMonth AND s.Amount > 0);

    UPDATE fa.DepreciationRun
    SET Status = 3, Number = @Number, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT RowVersion FROM fa.DepreciationRun WHERE Id = @Id;
    SELECT c.AssetId, a.InventoryNumber
    FROM @Completed AS c
    JOIN fa.Asset AS a ON a.Id = c.AssetId
    ORDER BY a.InventoryNumber;
END;
