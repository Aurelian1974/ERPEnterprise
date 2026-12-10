CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_SaveDetails
    @Id                     bigint,
    @CompanyId              int,
    @UserId                 int,
    @AccountingDate         date,
    @CommissionImmediately  bit,
    @Notes                  nvarchar(1000) = NULL,
    @RowVersion             binary(8),
    @Lines                  fa.AssetIntakeLineList READONLY,
    @Books                  fa.AssetIntakeBookList READONLY
AS
BEGIN
    -- Detaliile ciornei generate din sursa (02.15 M2 3.4, pasul M2.7b): pe fiecare linie existenta denumirea, grupa, clasa, locul, responsabilul,
    -- centrul de cost, departamentul, seria, anul, garantia, observatiile si regimurile; antetul: data contabila, PIF-ul la intrare, observatiile.
    -- Liniile raman pe loc (legaturile core.DocumentLink le refera Id-ul), iar valorile, bucatile, componentele si sursele nu se schimba.
    -- 65015 inexistenta, 65016 versiunea, 65115 intrarea nu e ciorna, 65116 liniile cerute nu sunt cele ale ciornei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetIntake WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Intrarea nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65115, N'Intrarea nu mai este ciornă; nu se mai modifică.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Intrarea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;
    IF (SELECT COUNT(*) FROM @Lines) <> (SELECT COUNT(*) FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id)
       OR EXISTS (SELECT 1 FROM @Lines AS l WHERE NOT EXISTS (SELECT 1 FROM fa.AssetIntakeLine AS x WHERE x.AssetIntakeId = @Id AND x.LineNumber = l.LineNumber))
        THROW 65116, N'Liniile trimise nu sunt cele ale ciornei; reîncărcați documentul.', 1;
    IF EXISTS (SELECT 1 FROM @Books AS b WHERE NOT EXISTS (SELECT 1 FROM @Lines AS l WHERE l.LineNumber = b.LineNumber))
        THROW 65116, N'Un regim nu are linia lui.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE l.CustodyId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM fa.AssetCustody AS c WHERE c.Id = l.CustodyId AND c.CompanyId = @CompanyId AND c.IsActive = 1))
        THROW 65116, N'Gestiunea aleasă nu există sau nu este activă în firma curentă.', 1;

    UPDATE fa.AssetIntake
    SET AccountingDate = @AccountingDate, CommissionImmediately = @CommissionImmediately, Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    UPDATE x
    SET LocationId = l.LocationId, ResponsibleEmployeeId = l.ResponsibleEmployeeId, CostCenterId = l.CostCenterId, DepartmentId = l.DepartmentId,
        CustodyId = l.CustodyId
    FROM fa.AssetIntakeLine AS x
    JOIN @Lines AS l ON l.LineNumber = x.LineNumber
    WHERE x.AssetIntakeId = @Id;

    UPDATE a
    SET Name = l.Name, AssetGroupId = l.AssetGroupId, ClassificationId = l.ClassificationId, SerialNumber = l.SerialNumber, ManufactureYear = l.ManufactureYear,
        WarrantyUntil = l.WarrantyUntil, Notes = l.Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN fa.AssetIntakeLine AS x ON x.AssetId = a.Id AND x.AssetIntakeId = @Id
    JOIN @Lines AS l ON l.LineNumber = x.LineNumber
    WHERE a.Status = 0;

    DELETE b
    FROM fa.AssetBook AS b
    JOIN fa.AssetIntakeLine AS x ON x.AssetId = b.AssetId AND x.AssetIntakeId = @Id;

    INSERT INTO fa.AssetBook (AssetId, BookCode, DepreciationProfileId, UsefulLifeMonths, LifeReasonId, PriorDepreciationMonths,
        PriorAccumulatedDepreciation, SalvageValue, UnitsTotal, CreatedBy)
    SELECT x.AssetId, b.BookCode, b.DepreciationProfileId, b.UsefulLifeMonths, b.LifeReasonId, b.PriorDepreciationMonths, b.PriorAccumulatedDepreciation,
        b.SalvageValue, b.UnitsTotal, @UserId
    FROM @Books AS b
    JOIN fa.AssetIntakeLine AS x ON x.AssetIntakeId = @Id AND x.LineNumber = b.LineNumber;

    SELECT Id, RowVersion FROM fa.AssetIntake WHERE Id = @Id;
END;
