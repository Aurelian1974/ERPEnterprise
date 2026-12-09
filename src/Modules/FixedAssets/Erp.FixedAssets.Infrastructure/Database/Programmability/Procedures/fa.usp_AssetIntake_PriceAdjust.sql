CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_PriceAdjust
    @CompanyId           int,
    @UserId              int,
    @TransactionTypeId   int,
    @Number              nvarchar(30),
    @DocumentDate        date,
    @PartnerId           int = NULL,
    @SourceDocumentRef   nvarchar(100) = NULL,
    @Lines               nvarchar(max)
AS
BEGIN
    -- Ajustarea valorii de intrare (02.15 M2 3.4, pasul M2.4b): documentul MFI cu tranzactia de sistem MFI-ADJ, validat la creare, un rand fa.AssetIntakeAdjustment
    -- pe fisa si randurile ADJUST din jurnal pe fiecare regim al fisei. Fisa neamortizata: luna documentului. Fisa amortizata: modificare prospectiva, din luna urmatoare
    -- ultimei amortizari (daca e dupa luna documentului). @Lines = JSON [{AssetId, Amount, SourceDocumentType, SourceDocumentId, SourceLineId}]. Intoarce Id-ul,
    -- modul de obtinere, fisele (cu locul curent) si sumele pe regim, pentru MijlocFixIntrat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Rows TABLE (AssetId bigint NOT NULL, Amount decimal(19,4) NOT NULL, SourceDocumentType varchar(40) NOT NULL, SourceDocumentId bigint NOT NULL,
        SourceLineId bigint NOT NULL);
    INSERT INTO @Rows (AssetId, Amount, SourceDocumentType, SourceDocumentId, SourceLineId)
    SELECT AssetId, Amount, SourceDocumentType, SourceDocumentId, SourceLineId
    FROM OPENJSON(@Lines) WITH (AssetId bigint, Amount decimal(19,4), SourceDocumentType varchar(40), SourceDocumentId bigint, SourceLineId bigint)
    WHERE Amount <> 0;

    IF NOT EXISTS (SELECT 1 FROM @Rows)
        THROW 65116, N'Ajustarea nu are nicio fișă cu diferență.', 1;
    IF EXISTS (SELECT 1 FROM @Rows AS r WHERE NOT EXISTS (SELECT 1 FROM fa.Asset AS a WHERE a.Id = r.AssetId AND a.CompanyId = @CompanyId AND a.[Status] NOT IN (0, 9)))
        THROW 65015, N'O fișă a ajustării nu există în firma curentă sau nu este intrată.', 1;

    DECLARE @Period date = DATEFROMPARTS(YEAR(@DocumentDate), MONTH(@DocumentDate), 1);
    DECLARE @Id bigint;
    INSERT INTO fa.AssetIntake (CompanyId, TransactionTypeId, Number, DocumentDate, AccountingDate, AcquisitionModeId, PartnerId, SourceDocumentRef, CurrencyCode,
        ExchangeRate, CommissionImmediately, Status, ValidatedAt, ValidatedBy, CreatedBy)
    SELECT TOP (1) @CompanyId, @TransactionTypeId, @Number, @DocumentDate, @DocumentDate, a.AcquisitionModeId, @PartnerId, @SourceDocumentRef, 'RON', 1, 0, 2,
           SYSUTCDATETIME(), @UserId, @UserId
    FROM @Rows AS r JOIN fa.Asset AS a ON a.Id = r.AssetId
    ORDER BY r.AssetId;
    SET @Id = SCOPE_IDENTITY();

    DECLARE @Adjusted TABLE (AdjustmentId bigint NOT NULL, AssetId bigint NOT NULL, Amount decimal(19,4) NOT NULL, PeriodDate date NOT NULL);
    INSERT INTO fa.AssetIntakeAdjustment (AssetIntakeId, AssetId, Amount, IsProspective, PeriodDate, SourceDocumentType, SourceDocumentId, SourceLineId, CreatedBy)
    OUTPUT inserted.Id, inserted.AssetId, inserted.Amount, inserted.PeriodDate INTO @Adjusted (AdjustmentId, AssetId, Amount, PeriodDate)
    SELECT @Id, r.AssetId, r.Amount, CASE WHEN d.LastPeriod IS NULL THEN 0 ELSE 1 END,
           CASE WHEN d.LastPeriod IS NOT NULL AND DATEADD(MONTH, 1, d.LastPeriod) > @Period THEN DATEADD(MONTH, 1, d.LastPeriod) ELSE @Period END,
           r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, @UserId
    FROM @Rows AS r
    OUTER APPLY (SELECT MAX(g.PeriodDate) AS LastPeriod FROM fa.AssetLedger AS g WHERE g.AssetId = r.AssetId AND g.MovementType = 'DEPRECIATION') AS d;

    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
    SELECT j.AssetId, b.BookCode, j.PeriodDate, 'ADJUST', j.Amount, 'FixedAssets.AssetIntake', @Id, j.AdjustmentId, @UserId
    FROM @Adjusted AS j
    JOIN fa.AssetBook AS b ON b.AssetId = j.AssetId;

    SELECT @Id AS Id, m.Code AS AcquisitionModeCode
    FROM fa.AssetIntake AS i JOIN fa.AcquisitionMode AS m ON m.Id = i.AcquisitionModeId
    WHERE i.Id = @Id;

    SELECT a.Id AS AssetId, a.InventoryNumber, a.AssetGroupId, a.ClassificationId, a.ParentAssetId, p.CostCenterId
    FROM fa.Asset AS a
    LEFT JOIN fa.AssetPlacement AS p ON p.AssetId = a.Id AND p.ValidTo IS NULL
    WHERE a.Id IN (SELECT AssetId FROM @Adjusted)
    ORDER BY a.Id;

    SELECT g.AssetId, g.BookCode, SUM(g.GrossDelta) AS GrossValue, CAST(0 AS decimal(19,4)) AS PriorDepreciation
    FROM fa.AssetLedger AS g
    WHERE g.DocumentType = 'FixedAssets.AssetIntake' AND g.DocumentId = @Id AND g.MovementType = 'ADJUST'
    GROUP BY g.AssetId, g.BookCode
    ORDER BY g.AssetId, g.BookCode;
END;
