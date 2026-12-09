CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_Validate
    @CompanyId          int,
    @UserId             int,
    @Id                 bigint,
    @RowVersion         binary(8),
    @Number             nvarchar(30),
    @CommissioningDate  date = NULL,
    @BelowThreshold     core.BigIdList READONLY
AS
BEGIN
    -- Validarea intrarii (02.15 M2 3.4), in tranzactia aplicatiei (SP-03); regulile cu date (prag, clasa, durate, loc, serie) le verifica handler-ul
    -- inainte. Aici: numarul documentului, numerele de inventar (fa.usp_Asset_AssignInventoryNumbers), starea fiselor (1 in curs de punere in
    -- functiune sau 2 in functiune cu PIF-ul la intrare), luna de inceput a amortizarii (prima zi a lunii de dupa PIF, M1 3.6), locul (fa.AssetPlacement)
    -- si jurnalul (INTAKE pe fiecare regim: valoarea de intrare + TVA nedeductibil + costul repartizat; amortizarea preluata). Intoarce fisele si
    -- valorile lor pe regim, pentru evenimentul MijlocFixIntrat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @DocumentDate date, @AccountingDate date;
    SELECT @Status = Status, @Current = RowVersion, @DocumentDate = DocumentDate, @AccountingDate = AccountingDate
    FROM fa.AssetIntake WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Intrarea nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65115, N'Intrarea nu mai este ciornă; a fost deja validată, stornată sau anulată.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Intrarea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;
    IF NOT EXISTS (SELECT 1 FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id)
        THROW 65116, N'Intrarea nu are nicio linie.', 1;
    IF @CommissioningDate IS NOT NULL AND @CommissioningDate < @DocumentDate
        THROW 65116, N'Data punerii în funcțiune nu poate fi înaintea datei intrării.', 1;

    UPDATE fa.AssetIntake
    SET Number = @Number, Status = 2, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    DECLARE @Assets core.BigIdList;
    INSERT INTO @Assets (Id) SELECT AssetId FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id;

    DECLARE @Numbers TABLE (AssetId bigint NOT NULL PRIMARY KEY, InventoryNumber nvarchar(30) NOT NULL);
    INSERT INTO @Numbers (AssetId, InventoryNumber)
    EXEC fa.usp_Asset_AssignInventoryNumbers @CompanyId = @CompanyId, @UserId = @UserId, @AssetIds = @Assets;

    DECLARE @Start date = CASE WHEN @CommissioningDate IS NULL THEN NULL
                               ELSE DATEADD(MONTH, 1, DATEFROMPARTS(YEAR(@CommissioningDate), MONTH(@CommissioningDate), 1)) END;

    UPDATE a
    SET Status = CASE WHEN @CommissioningDate IS NULL THEN 1 ELSE 2 END, CommissioningDate = @CommissioningDate, IntakeDate = @DocumentDate,
        BelowThreshold = CASE WHEN EXISTS (SELECT 1 FROM @BelowThreshold AS t WHERE t.Id = a.Id) THEN 1 ELSE 0 END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN @Assets AS i ON i.Id = a.Id;

    UPDATE b
    SET DepreciationStart = @Start, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.AssetBook AS b
    JOIN @Assets AS i ON i.Id = b.AssetId;

    INSERT INTO fa.AssetPlacement (AssetId, ValidFrom, LocationId, ResponsibleEmployeeId, CostCenterId, DepartmentId, SourceDocumentType, SourceDocumentId,
        CreatedBy)
    SELECT l.AssetId, @DocumentDate, l.LocationId, l.ResponsibleEmployeeId, l.CostCenterId, l.DepartmentId, 'FixedAssets.AssetIntake', @Id, @UserId
    FROM fa.AssetIntakeLine AS l
    WHERE l.AssetIntakeId = @Id;

    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
    SELECT l.AssetId, b.BookCode, DATEFROMPARTS(YEAR(@AccountingDate), MONTH(@AccountingDate), 1), 'INTAKE',
           l.IntakeValue + l.NonDeductibleVat + l.AdditionalCost, b.PriorAccumulatedDepreciation, 'FixedAssets.AssetIntake', @Id, l.Id, @UserId
    FROM fa.AssetIntakeLine AS l
    JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId
    WHERE l.AssetIntakeId = @Id;

    SELECT l.AssetId, l.LineNumber, a.InventoryNumber, a.AssetGroupId, a.ClassificationId, a.ParentAssetId, l.CostCenterId
    FROM fa.AssetIntakeLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE l.AssetIntakeId = @Id
    ORDER BY l.LineNumber;

    SELECT g.AssetId, g.BookCode, g.GrossDelta AS GrossValue, g.DepreciationDelta AS PriorDepreciation
    FROM fa.AssetLedger AS g
    WHERE g.DocumentType = 'FixedAssets.AssetIntake' AND g.DocumentId = @Id AND g.MovementType = 'INTAKE'
    ORDER BY g.AssetId, g.BookCode;

    SELECT RowVersion FROM fa.AssetIntake WHERE Id = @Id;
END;
