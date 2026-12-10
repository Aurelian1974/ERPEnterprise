CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_Validate
    @CompanyId          int,
    @UserId             int,
    @Id                 bigint,
    @RowVersion         binary(8),
    @Number             nvarchar(30),
    @BelowThreshold     core.BigIdList READONLY
AS
BEGIN
    -- Validarea intrarii (02.15 M2 3.4), in tranzactia aplicatiei (SP-03); regulile cu date (prag, clasa, durate, loc, serie) le verifica handler-ul
    -- inainte. Aici: numarul documentului, numerele de inventar (fa.usp_Asset_AssignInventoryNumbers), starea fiselor (1 in curs de punere in
    -- functiune; PIF-ul la intrare il genereaza aplicatia dupa validare, ca document PIF-MFI, M2.3), locul (fa.AssetPlacement)
    -- si jurnalul (INTAKE pe fiecare regim: valoarea de intrare + TVA nedeductibil + costul repartizat, plus pe IFRS dobanda doar IFRS a investitiei, M2.5b;
    -- amortizarea preluata). Intoarce fisele si
    -- valorile lor pe regim, pentru evenimentul MijlocFixIntrat.
    -- Preluarea initiala (MFI-INI, M2.6): fisele isi pastreaza numarul rezervat la import, au data intrarii si data PIF ale clientului si intra direct in
    -- functiune (starea 2, luna de inceput dupa conventia profilului, fara PIF-MFI); jurnalul primeste valoarea fiecarui regim, deprecierea si rezerva.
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

    UPDATE fa.AssetIntake
    SET Number = @Number, Status = 2, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    DECLARE @Assets core.BigIdList;
    INSERT INTO @Assets (Id) SELECT AssetId FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id;

    DECLARE @Numbers TABLE (AssetId bigint NOT NULL PRIMARY KEY, InventoryNumber nvarchar(30) NOT NULL);
    INSERT INTO @Numbers (AssetId, InventoryNumber)
    EXEC fa.usp_Asset_AssignInventoryNumbers @CompanyId = @CompanyId, @UserId = @UserId, @AssetIds = @Assets;

    UPDATE a
    SET Status = CASE WHEN l.OpeningCommissioningDate IS NOT NULL THEN 2 ELSE 1 END, IntakeDate = COALESCE(l.OpeningIntakeDate, @DocumentDate),
        CommissioningDate = l.OpeningCommissioningDate,
        BelowThreshold = CASE WHEN EXISTS (SELECT 1 FROM @BelowThreshold AS t WHERE t.Id = a.Id) THEN 1 ELSE 0 END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN fa.AssetIntakeLine AS l ON l.AssetId = a.Id AND l.AssetIntakeId = @Id;

    -- Luna de inceput a fiselor preluate in functiune, ca la PIF (fa.usp_AssetCommissioning_Validate): luna urmatoare PIF-ului sau luna lui, dupa conventie.
    UPDATE b
    SET DepreciationStart = CASE WHEN COALESCE(CASE WHEN b.BookCode = 'IFRS' THEN gb.StartConvention END, p.StartConvention) = 1
                                 THEN DATEADD(MONTH, 1, DATEFROMPARTS(YEAR(l.OpeningCommissioningDate), MONTH(l.OpeningCommissioningDate), 1))
                                 ELSE DATEFROMPARTS(YEAR(l.OpeningCommissioningDate), MONTH(l.OpeningCommissioningDate), 1) END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.AssetBook AS b
    JOIN fa.AssetIntakeLine AS l ON l.AssetId = b.AssetId AND l.AssetIntakeId = @Id
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
    LEFT JOIN fa.AssetGroupBook AS gb ON gb.AssetGroupId = a.AssetGroupId AND gb.BookCode = b.BookCode
    WHERE l.OpeningCommissioningDate IS NOT NULL;

    INSERT INTO fa.AssetPlacement (AssetId, ValidFrom, LocationId, ResponsibleEmployeeId, CostCenterId, DepartmentId, SourceDocumentType, SourceDocumentId,
        CreatedBy, CustodyId)
    SELECT l.AssetId, @DocumentDate, l.LocationId, l.ResponsibleEmployeeId, l.CostCenterId, l.DepartmentId, 'FixedAssets.AssetIntake', @Id, @UserId,
           l.CustodyId
    FROM fa.AssetIntakeLine AS l
    WHERE l.AssetIntakeId = @Id;

    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, DocumentType,
        DocumentId, DocumentLineId, CreatedBy)
    SELECT l.AssetId, b.BookCode, DATEFROMPARTS(YEAR(@AccountingDate), MONTH(@AccountingDate), 1), 'INTAKE',
           COALESCE(b.OpeningGrossValue, l.IntakeValue + l.NonDeductibleVat + l.AdditionalCost)
               + CASE WHEN b.BookCode = 'IFRS' THEN l.IfrsExtraValue ELSE 0 END, b.PriorAccumulatedDepreciation, b.OpeningImpairment,
           b.OpeningRevaluationReserve, 'FixedAssets.AssetIntake', @Id, l.Id, @UserId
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
