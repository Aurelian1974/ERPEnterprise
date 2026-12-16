CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_Save
    @Id                     bigint = NULL,
    @CompanyId              int,
    @UserId                 int,
    @TransactionTypeId      int,
    @DocumentDate           date,
    @AccountingDate         date,
    @AcquisitionModeId      int,
    @PartnerId              int = NULL,
    @SourceDocumentRef      nvarchar(100) = NULL,
    @CurrencyCode           char(3) = NULL,
    @ExchangeRate           decimal(19,8) = NULL,
    @CommissionImmediately  bit = 0,
    @IsLeased               bit = 0,
    @Notes                  nvarchar(1000) = NULL,
    @RowVersion             binary(8) = NULL,
    @Lines                  fa.AssetIntakeLineList READONLY,
    @Books                  fa.AssetIntakeBookList READONLY
AS
BEGIN
    -- Ciorna intrarii de mijloc fix (02.15 M2 3.4), in tranzactia aplicatiei (SP-03): antetul, liniile si, pe fiecare linie, fisa-ciorna (starea 0,
    -- fara numar) cu regimurile ei. Liniile ciornei se inlocuiesc la fiecare salvare (fisele-ciorna nu sunt referite de alte documente, SQL-15).
    -- Componentele (ParentLineNumber) primesc fisa parinte si numarul de ordine sub ea. 65015 inexistenta, 65016 versiunea, 65115 intrarea nu e ciorna,
    -- 65116 locatia, responsabilul, centrul de cost sau departamentul unei linii nu e al firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE l.ParentLineNumber IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM @Lines AS p WHERE p.LineNumber = l.ParentLineNumber AND p.ParentLineNumber IS NULL))
        THROW 65116, N'Componenta trebuie legată de o linie principală a aceleiași intrări.', 1;
    IF EXISTS (SELECT 1 FROM @Books AS b WHERE NOT EXISTS (SELECT 1 FROM @Lines AS l WHERE l.LineNumber = b.LineNumber))
        THROW 65116, N'Un regim nu are linia lui.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE l.CustodyId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM fa.AssetCustody AS c WHERE c.Id = l.CustodyId AND c.CompanyId = @CompanyId AND c.IsActive = 1))
        THROW 65116, N'Gestiunea aleasă nu există sau nu este activă în firma curentă.', 1;
    -- Referintele sunt ale firmei curente (SP-25; R115).
    IF EXISTS (SELECT 1 FROM @Lines AS l
               WHERE (l.LocationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Location AS x WHERE x.Id = l.LocationId AND x.CompanyId = @CompanyId))
                  OR (l.ResponsibleEmployeeId IS NOT NULL
                      AND NOT EXISTS (SELECT 1 FROM core.Employee AS x WHERE x.Id = l.ResponsibleEmployeeId AND x.CompanyId = @CompanyId))
                  OR (l.CostCenterId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS x WHERE x.Id = l.CostCenterId
                      AND x.CompanyId = @CompanyId AND x.DimensionType = 'COST_CENTER'))
                  OR (l.DepartmentId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS x WHERE x.Id = l.DepartmentId
                      AND x.CompanyId = @CompanyId)))
        THROW 65116, N'Locația, responsabilul, centrul de cost sau departamentul unei linii nu este al firmei.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.AssetIntake (CompanyId, TransactionTypeId, DocumentDate, AccountingDate, AcquisitionModeId, PartnerId, SourceDocumentRef, CurrencyCode,
            ExchangeRate, CommissionImmediately, Status, Notes, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @DocumentDate, @AccountingDate, @AcquisitionModeId, @PartnerId, @SourceDocumentRef, @CurrencyCode,
            @ExchangeRate, @CommissionImmediately, 1, @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = Status, @Current = RowVersion FROM fa.AssetIntake WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Intrarea nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65115, N'Intrarea nu mai este ciornă; nu se mai modifică.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 65016, N'Intrarea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

        UPDATE fa.AssetIntake
        SET TransactionTypeId = @TransactionTypeId, DocumentDate = @DocumentDate, AccountingDate = @AccountingDate, AcquisitionModeId = @AcquisitionModeId,
            PartnerId = @PartnerId, SourceDocumentRef = @SourceDocumentRef, CurrencyCode = @CurrencyCode, ExchangeRate = @ExchangeRate,
            CommissionImmediately = @CommissionImmediately, Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        DECLARE @Old core.BigIdList;
        INSERT INTO @Old (Id) SELECT AssetId FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id;
        DELETE FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id;
        DELETE b FROM fa.AssetBook AS b JOIN @Old AS o ON o.Id = b.AssetId;
        -- Componentele inaintea parintilor (FK_Asset_Parent).
        DELETE a FROM fa.Asset AS a JOIN @Old AS o ON o.Id = a.Id WHERE a.ParentAssetId IS NOT NULL AND a.Status = 0;
        DELETE a FROM fa.Asset AS a JOIN @Old AS o ON o.Id = a.Id WHERE a.Status = 0;
    END;

    DECLARE @Map TABLE (LineNumber smallint NOT NULL PRIMARY KEY, AssetId bigint NOT NULL);
    MERGE fa.Asset AS target
    USING @Lines AS l ON 1 = 0
    WHEN NOT MATCHED THEN
        INSERT (CompanyId, Name, ItemId, ItemVariantId, AssetGroupId, ClassificationId, AcquisitionModeId, Status, IntakeDate, SerialNumber, ManufactureYear,
            SupplierPartnerId, WarrantyUntil, IsLeased, Notes, CreatedBy)
        VALUES (@CompanyId, l.Name, l.ItemId, l.ItemVariantId, l.AssetGroupId, l.ClassificationId, @AcquisitionModeId, 0, @DocumentDate, l.SerialNumber,
            l.ManufactureYear, COALESCE(l.SupplierPartnerId, @PartnerId), l.WarrantyUntil, @IsLeased, l.Notes, @UserId)
    OUTPUT l.LineNumber, inserted.Id INTO @Map (LineNumber, AssetId);

    -- Componentele: fisa parinte si numarul de ordine sub ea (1, 2... dupa linie).
    UPDATE a
    SET ParentAssetId = pm.AssetId, ComponentNo = c.ComponentNo
    FROM fa.Asset AS a
    JOIN @Map AS m ON m.AssetId = a.Id
    JOIN (SELECT LineNumber, ParentLineNumber, ROW_NUMBER() OVER (PARTITION BY ParentLineNumber ORDER BY LineNumber) AS ComponentNo
          FROM @Lines WHERE ParentLineNumber IS NOT NULL) AS c ON c.LineNumber = m.LineNumber
    JOIN @Map AS pm ON pm.LineNumber = c.ParentLineNumber;

    INSERT INTO fa.AssetIntakeLine (AssetIntakeId, LineNumber, AssetId, ParentLineNumber, IntakeValue, NonDeductibleVat, AdditionalCost, LocationId,
        ResponsibleEmployeeId, CostCenterId, DepartmentId, SourceDocumentType, SourceDocumentId, SourceLineId, CustodyId)
    SELECT @Id, l.LineNumber, m.AssetId, l.ParentLineNumber, l.IntakeValue, l.NonDeductibleVat, l.AdditionalCost, l.LocationId, l.ResponsibleEmployeeId,
        l.CostCenterId, l.DepartmentId, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.CustodyId
    FROM @Lines AS l
    JOIN @Map AS m ON m.LineNumber = l.LineNumber;

    INSERT INTO fa.AssetBook (AssetId, BookCode, DepreciationProfileId, UsefulLifeMonths, LifeReasonId, PriorDepreciationMonths,
        PriorAccumulatedDepreciation, SalvageValue, UnitsTotal, CreatedBy)
    SELECT m.AssetId, b.BookCode, b.DepreciationProfileId, b.UsefulLifeMonths, b.LifeReasonId, b.PriorDepreciationMonths, b.PriorAccumulatedDepreciation,
        b.SalvageValue, b.UnitsTotal, @UserId
    FROM @Books AS b
    JOIN @Map AS m ON m.LineNumber = b.LineNumber;

    SELECT Id, RowVersion FROM fa.AssetIntake WHERE Id = @Id;
END;
