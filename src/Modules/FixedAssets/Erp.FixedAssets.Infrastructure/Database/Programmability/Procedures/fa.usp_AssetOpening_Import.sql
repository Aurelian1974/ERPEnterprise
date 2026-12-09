CREATE OR ALTER PROCEDURE fa.usp_AssetOpening_Import
    @CompanyId  int,
    @UserId     int,
    @IntakeId   bigint,
    @Lines      fa.AssetOpeningLineList READONLY,
    @Books      fa.AssetOpeningBookList READONLY
AS
BEGIN
    -- Preluarea initiala (02.15 M2 3.8, pasul M2.6): datele clientului pe ciorna MFI-INI tocmai salvata (fa.usp_AssetIntake_Save), in tranzactia importului.
    -- Numarul de inventar al fiecarei linii se rezerva pe fisa-ciorna (fa.usp_InventoryNumber_Reserve: unic in firma pe tot istoricul, 65104; seria
    -- continua dupa el), apoi data intrarii, data PIF si valorile pe regim (valoarea de intrare, deprecierea, rezerva). Ciorna anulata isi elibereaza
    -- numerele (fisele-ciorna se sterg).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Behavior varchar(60);
    SELECT @Status = i.Status, @Behavior = t.Behavior
    FROM fa.AssetIntake AS i WITH (UPDLOCK, HOLDLOCK)
    JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    WHERE i.Id = @IntakeId AND i.CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Intrarea nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65115, N'Datele preluării se scriu doar pe ciornă.', 1;
    IF @Behavior <> 'Intake.OpeningBalance'
        THROW 65116, N'Doar intrarea de preluare inițială (MFI-INI) primește numerele și valorile clientului.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS x WHERE NOT EXISTS (SELECT 1 FROM fa.AssetIntakeLine AS l WHERE l.AssetIntakeId = @IntakeId AND l.LineNumber = x.LineNumber))
        OR EXISTS (SELECT 1 FROM fa.AssetIntakeLine AS l WHERE l.AssetIntakeId = @IntakeId AND NOT EXISTS (SELECT 1 FROM @Lines AS x WHERE x.LineNumber = l.LineNumber))
        THROW 65116, N'Liniile preluării nu corespund liniilor ciornei.', 1;
    IF EXISTS (SELECT 1 FROM @Lines WHERE CommissioningDate < IntakeDate)
        THROW 65116, N'Data PIF este înaintea datei intrării.', 1;
    IF EXISTS (SELECT 1 FROM @Books WHERE GrossValue < 0 OR Impairment < 0 OR RevaluationReserve < 0)
        THROW 65116, N'Valorile preluate nu pot fi negative.', 1;
    IF EXISTS (SELECT 1 FROM @Books AS x WHERE NOT EXISTS (
            SELECT 1 FROM fa.AssetIntakeLine AS l JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId
            WHERE l.AssetIntakeId = @IntakeId AND l.LineNumber = x.LineNumber AND b.BookCode = x.BookCode))
        THROW 65116, N'Un regim preluat nu există pe fișa liniei.', 1;

    -- Numerele, pe rand: rezervarea verifica unicitatea si muta seria (blocata prin UPDATE).
    DECLARE @LineNumber smallint = (SELECT MIN(LineNumber) FROM @Lines), @AssetId bigint, @Number nvarchar(30);
    WHILE @LineNumber IS NOT NULL
    BEGIN
        SELECT @AssetId = l.AssetId, @Number = LTRIM(RTRIM(x.InventoryNumber))
        FROM @Lines AS x
        JOIN fa.AssetIntakeLine AS l ON l.AssetIntakeId = @IntakeId AND l.LineNumber = x.LineNumber
        WHERE x.LineNumber = @LineNumber;

        EXEC fa.usp_InventoryNumber_Reserve @CompanyId = @CompanyId, @UserId = @UserId, @InventoryNumber = @Number, @ExcludeAssetId = @AssetId;

        UPDATE fa.Asset SET InventoryNumber = @Number, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @AssetId;

        SET @LineNumber = (SELECT MIN(LineNumber) FROM @Lines WHERE LineNumber > @LineNumber);
    END;

    UPDATE l
    SET OpeningIntakeDate = x.IntakeDate, OpeningCommissioningDate = x.CommissioningDate
    FROM fa.AssetIntakeLine AS l
    JOIN @Lines AS x ON x.LineNumber = l.LineNumber
    WHERE l.AssetIntakeId = @IntakeId;

    UPDATE b
    SET OpeningGrossValue = x.GrossValue, OpeningImpairment = x.Impairment, OpeningRevaluationReserve = x.RevaluationReserve,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.AssetBook AS b
    JOIN fa.AssetIntakeLine AS l ON l.AssetId = b.AssetId AND l.AssetIntakeId = @IntakeId
    JOIN @Books AS x ON x.LineNumber = l.LineNumber AND x.BookCode = b.BookCode;

    UPDATE fa.AssetIntake SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @IntakeId;
    SELECT Id, RowVersion FROM fa.AssetIntake WHERE Id = @IntakeId;
END;
