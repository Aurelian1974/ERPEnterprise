CREATE OR ALTER PROCEDURE core.usp_NomenclatureImport_Apply
    @BatchId int,
    @UserId  int
AS
BEGIN
    -- Aplicarea propunerilor acceptate (02.04 A6 3.7 pasul 3), intr-o singura tranzactie: codurile noi cu ValidFrom = 1 ianuarie al anului,
    -- cele eliminate cu ValidTo = 31 decembrie al anului anterior, descrierile actualizate, articolele si variantele mutate pe inlocuitorul
    -- ales. Un cod NC8 eliminat si folosit, fara inlocuitor si fara marcarea pentru revizuire, opreste aplicarea (50050). Respinsele raman
    -- in lot. Termenii de livrare, natura si transportul nu se sterg: devin inactivi; marcajele ERP-ului nu se ating. Istoricul NC8
    -- (core.CnCodeHistory, N1.5): codul eliminat isi inchide versiunea, codul nou sau readus si cel modificat deschid una de la 1 ianuarie,
    -- iar versiunea precedenta se inchide la 31 decembrie; perioadele vechi nu se sterg.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Year smallint = (SELECT [Year] FROM core.NomenclatureImportBatch WITH (UPDLOCK, HOLDLOCK) WHERE Id = @BatchId AND Status = 1);
    IF @Year IS NULL
        THROW 50027, N'Lotul de import nu există sau a fost deja aplicat.', 1;

    DECLARE @From date = DATEFROMPARTS(@Year, 1, 1);
    DECLARE @To date = DATEFROMPARTS(@Year - 1, 12, 31);

    IF EXISTS (
        SELECT 1 FROM core.NomenclatureImportLine AS l
        WHERE l.BatchId = @BatchId AND l.Nomenclature = 'CN' AND l.ChangeKind = 2 AND l.Decision = 1 AND l.Kind = 5
          AND l.ReplacementCode IS NULL AND l.ReviewItems = 0
          AND (EXISTS (SELECT 1 FROM core.Item AS i WHERE i.CnCode = l.Code) OR EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.CnCode = l.Code)))
        THROW 50050, N'Un cod NC8 eliminat este folosit de articole: alegeți înlocuitorul sau marcați articolele pentru revizuire.', 1;

    -- Parintele unui rand acceptat exista deja sau vine in acelasi lot, acceptat (FK_CnCode_Parent).
    IF EXISTS (
        SELECT 1 FROM core.NomenclatureImportLine AS l
        WHERE l.BatchId = @BatchId AND l.Nomenclature = 'CN' AND l.ChangeKind IN (1, 3) AND l.Decision = 1 AND l.ParentKey IS NOT NULL
          AND NOT EXISTS (SELECT 1 FROM core.CnCode AS c WHERE c.[Key] = l.ParentKey)
          AND NOT EXISTS (SELECT 1 FROM core.NomenclatureImportLine AS p
                          WHERE p.BatchId = @BatchId AND p.Nomenclature = 'CN' AND p.ChangeKind = 1 AND p.Decision = 1 AND p.[Key] = l.ParentKey))
        THROW 50021, N'Un rând acceptat are gruparea părinte respinsă: acceptați și gruparea sau respingeți rândul.', 1;

    BEGIN TRANSACTION;

    -- NC8: eliminate, apoi noi (o cheie readusa redevine in vigoare), apoi modificate.
    UPDATE c SET ValidTo = CASE WHEN @To < DATEADD(day, -1, c.ValidFrom) THEN DATEADD(day, -1, c.ValidFrom) ELSE @To END,
                 ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.CnCode AS c
    JOIN core.NomenclatureImportLine AS l ON l.[Key] = c.[Key]
    WHERE l.BatchId = @BatchId AND l.Nomenclature = 'CN' AND l.ChangeKind = 2 AND l.Decision = 1;

    UPDATE i SET CnCode = l.ReplacementCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.Item AS i
    JOIN core.NomenclatureImportLine AS l ON l.Code = i.CnCode
    WHERE l.BatchId = @BatchId AND l.Nomenclature = 'CN' AND l.ChangeKind = 2 AND l.Decision = 1 AND l.ReplacementCode IS NOT NULL;

    UPDATE v SET CnCode = l.ReplacementCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.ItemVariant AS v
    JOIN core.NomenclatureImportLine AS l ON l.Code = v.CnCode
    WHERE l.BatchId = @BatchId AND l.Nomenclature = 'CN' AND l.ChangeKind = 2 AND l.Decision = 1 AND l.ReplacementCode IS NOT NULL;

    MERGE core.CnCode AS target
    USING (SELECT * FROM core.NomenclatureImportLine WHERE BatchId = @BatchId AND Nomenclature = 'CN' AND ChangeKind = 1 AND Decision = 1) AS source
    ON target.[Key] = source.[Key]
    WHEN MATCHED THEN
        UPDATE SET Code = source.Code, Kind = source.Kind, ParentKey = source.ParentKey, DashLevel = source.DashLevel, SortOrder = source.SortOrder,
                   NameRo = source.NewNameRo, NameEn = source.NewNameEn, SupplementaryUom = source.NewSupplementaryUom, ValidFrom = @From, ValidTo = NULL,
                   SourceVersion = @Year, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHEN NOT MATCHED THEN
        INSERT ([Key], Code, Kind, ParentKey, DashLevel, SortOrder, NameRo, NameEn, SupplementaryUom, ValidFrom, SourceVersion, ModifiedBy)
        VALUES (source.[Key], source.Code, source.Kind, source.ParentKey, source.DashLevel, source.SortOrder, source.NewNameRo, source.NewNameEn,
                source.NewSupplementaryUom, @From, @Year, @UserId);

    UPDATE c SET NameRo = l.NewNameRo, NameEn = ISNULL(l.NewNameEn, c.NameEn), SupplementaryUom = l.NewSupplementaryUom, ParentKey = l.ParentKey,
                 DashLevel = ISNULL(l.DashLevel, c.DashLevel), SortOrder = ISNULL(l.SortOrder, c.SortOrder), SourceVersion = @Year,
                 ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.CnCode AS c
    JOIN core.NomenclatureImportLine AS l ON l.[Key] = c.[Key]
    WHERE l.BatchId = @BatchId AND l.Nomenclature = 'CN' AND l.ChangeKind = 3 AND l.Decision = 1;

    -- Istoricul: versiunile deschise ale codurilor eliminate se inchid ca in core.CnCode; noile si modificatele inchid versiunea anterioara
    -- si deschid una de la @From (o versiune care incepe chiar la @From, dintr-un lot anterior al aceluiasi an, se actualizeaza).
    UPDATE h SET ValidTo = CASE WHEN @To < DATEADD(day, -1, h.ValidFrom) THEN DATEADD(day, -1, h.ValidFrom) ELSE @To END
    FROM core.CnCodeHistory AS h
    JOIN core.NomenclatureImportLine AS l ON l.[Key] = h.[Key]
    WHERE l.BatchId = @BatchId AND l.Nomenclature = 'CN' AND l.Decision = 1 AND h.ValidTo IS NULL
      AND (l.ChangeKind = 2 OR (l.ChangeKind IN (1, 3) AND h.ValidFrom < @From));

    MERGE core.CnCodeHistory AS target
    USING (SELECT c.[Key], c.Code, c.Kind, c.NameRo, c.NameEn, c.SupplementaryUom
           FROM core.CnCode AS c
           JOIN core.NomenclatureImportLine AS l ON l.[Key] = c.[Key]
           WHERE l.BatchId = @BatchId AND l.Nomenclature = 'CN' AND l.ChangeKind IN (1, 3) AND l.Decision = 1) AS source
    ON target.[Key] = source.[Key] AND target.ValidFrom = @From
    WHEN MATCHED THEN
        UPDATE SET Code = source.Code, Kind = source.Kind, NameRo = source.NameRo, NameEn = source.NameEn, SupplementaryUom = source.SupplementaryUom,
                   ValidTo = NULL, SourceVersion = @Year
    WHEN NOT MATCHED THEN
        INSERT ([Key], Code, Kind, NameRo, NameEn, SupplementaryUom, ValidFrom, SourceVersion)
        VALUES (source.[Key], source.Code, source.Kind, source.NameRo, source.NameEn, source.SupplementaryUom, @From, @Year);

    -- Termenii de livrare: noi fara marcaje (le pune utilizatorul), modificati doar ca denumire, eliminati inactivi.
    MERGE core.DeliveryTerm AS target
    USING (SELECT * FROM core.NomenclatureImportLine WHERE BatchId = @BatchId AND Nomenclature = 'DT' AND ChangeKind IN (1, 3) AND Decision = 1) AS source
    ON target.Code = source.Code
    WHEN MATCHED THEN UPDATE SET NameRo = source.NewNameRo, NameEn = source.NewNameEn, IsActive = 1, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHEN NOT MATCHED THEN INSERT (Code, NameRo, NameEn, MainCarriagePaidBySeller, InsurancePaidBySeller, ModifiedBy)
                          VALUES (source.Code, source.NewNameRo, source.NewNameEn, 0, 0, @UserId);

    UPDATE t SET IsActive = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.DeliveryTerm AS t JOIN core.NomenclatureImportLine AS l ON l.Code = t.Code
    WHERE l.BatchId = @BatchId AND l.Nomenclature = 'DT' AND l.ChangeKind = 2 AND l.Decision = 1;

    -- Natura tranzactiei: intai grupele, apoi codurile (cheia straina spre grupa).
    MERGE core.TransactionNature AS target
    USING (SELECT * FROM core.NomenclatureImportLine WHERE BatchId = @BatchId AND Nomenclature = 'TN' AND ChangeKind IN (1, 3) AND Decision = 1
           AND ParentKey IS NULL) AS source
    ON target.Code = source.Code
    WHEN MATCHED THEN UPDATE SET NameRo = source.NewNameRo, NameEn = source.NewNameEn, ParentCode = NULL, IsActive = 1, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHEN NOT MATCHED THEN INSERT (Code, ParentCode, NameRo, NameEn, ModifiedBy) VALUES (source.Code, NULL, source.NewNameRo, source.NewNameEn, @UserId);

    MERGE core.TransactionNature AS target
    USING (SELECT * FROM core.NomenclatureImportLine WHERE BatchId = @BatchId AND Nomenclature = 'TN' AND ChangeKind IN (1, 3) AND Decision = 1
           AND ParentKey IS NOT NULL) AS source
    ON target.Code = source.Code
    WHEN MATCHED THEN UPDATE SET NameRo = source.NewNameRo, NameEn = source.NewNameEn, ParentCode = source.ParentKey, IsActive = 1,
                                 ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHEN NOT MATCHED THEN INSERT (Code, ParentCode, NameRo, NameEn, ModifiedBy) VALUES (source.Code, source.ParentKey, source.NewNameRo, source.NewNameEn, @UserId);

    UPDATE t SET IsActive = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.TransactionNature AS t JOIN core.NomenclatureImportLine AS l ON l.Code = t.Code
    WHERE l.BatchId = @BatchId AND l.Nomenclature = 'TN' AND l.ChangeKind = 2 AND l.Decision = 1;

    MERGE core.TransportMode AS target
    USING (SELECT * FROM core.NomenclatureImportLine WHERE BatchId = @BatchId AND Nomenclature = 'TM' AND ChangeKind IN (1, 3) AND Decision = 1) AS source
    ON target.Code = source.Code
    WHEN MATCHED THEN UPDATE SET NameRo = source.NewNameRo, NameEn = source.NewNameEn, IsActive = 1, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHEN NOT MATCHED THEN INSERT (Code, NameRo, NameEn, ModifiedBy) VALUES (source.Code, source.NewNameRo, source.NewNameEn, @UserId);

    UPDATE t SET IsActive = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.TransportMode AS t JOIN core.NomenclatureImportLine AS l ON l.Code = t.Code
    WHERE l.BatchId = @BatchId AND l.Nomenclature = 'TM' AND l.ChangeKind = 2 AND l.Decision = 1;

    UPDATE core.NomenclatureImportBatch SET Status = 2, AppliedAt = SYSUTCDATETIME(), AppliedBy = @UserId WHERE Id = @BatchId;

    COMMIT;
END;
