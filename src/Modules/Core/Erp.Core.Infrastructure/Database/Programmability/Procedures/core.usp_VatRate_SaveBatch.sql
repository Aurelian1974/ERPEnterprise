CREATE OR ALTER PROCEDURE core.usp_VatRate_SaveBatch
    @Rows   core.VatRateList READONLY,
    @UserId int
AS
BEGIN
    -- Cotele TVA editate in tabel (macheta 07), salvate impreuna (P6). O cota folosita nu se modifica: i se poate pune doar
    -- „valabil pana la”, iar o schimbare de lege se face cu o cota noua. Perioadele aceluiasi cod nu se suprapun.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM @Rows AS r JOIN core.VatRate AS v WITH (UPDLOCK, HOLDLOCK) ON v.Id = r.Id WHERE v.RowVersion <> r.RowVersion OR r.RowVersion IS NULL)
        THROW 50006, N'O cotă TVA a fost modificată de alt utilizator; reîncărcați datele.', 1;

    IF EXISTS (SELECT 1 FROM @Rows AS r WHERE r.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.VatRate AS v WHERE v.Id = r.Id))
        THROW 50027, N'O cotă TVA nu există.', 1;

    -- „Folosita” = referita de orice tabel, din orice modul (articole, linii de comenzi, receptii, facturi etc.): documentele citesc
    -- procentul din cota, deci o cota referita nu-si mai schimba codul, procentul, categoria sau inceputul. Tabelele se afla din cheile
    -- straine catre core.VatRate (fara nume din alte module); rolul aplicatiei are SELECT pe scheme, deci SQL-ul dinamic ruleaza.
    CREATE TABLE #Changed (Id int NOT NULL PRIMARY KEY);
    INSERT INTO #Changed (Id)
    SELECT v.Id
    FROM @Rows AS r JOIN core.VatRate AS v ON v.Id = r.Id
    WHERE r.Code <> v.Code OR r.[Percent] <> v.[Percent] OR r.Category <> v.Category OR r.ValidFrom <> v.ValidFrom;

    IF EXISTS (SELECT 1 FROM #Changed)
    BEGIN
        DECLARE @Probe nvarchar(max) = N'', @Used bit = 0;
        SELECT @Probe = @Probe + N' OR EXISTS (SELECT 1 FROM ' + QUOTENAME(OBJECT_SCHEMA_NAME(fk.parent_object_id)) + N'.'
            + QUOTENAME(OBJECT_NAME(fk.parent_object_id)) + N' AS t JOIN #Changed AS c ON c.Id = t.'
            + QUOTENAME(COL_NAME(fkc.parent_object_id, fkc.parent_column_id)) + N')'
        FROM sys.foreign_keys AS fk
        JOIN sys.foreign_key_columns AS fkc ON fkc.constraint_object_id = fk.object_id
        WHERE fk.referenced_object_id = OBJECT_ID(N'core.VatRate');

        IF @Probe <> N''
        BEGIN
            SET @Probe = N'SELECT @Used = CASE WHEN 1 = 0' + @Probe + N' THEN 1 ELSE 0 END;';
            -- SP-27: o eroare de sintaxa in SQL dinamic nu opreste procedura nici cu XACT_ABORT ON; CATCH-ul o retrimite, ca proba sa nu treaca drept „nefolosita”.
            BEGIN TRY
                EXEC sys.sp_executesql @Probe, N'@Used bit OUTPUT', @Used = @Used OUTPUT;
            END TRY
            BEGIN CATCH
                THROW;
            END CATCH;
        END;

        IF @Used = 1
            THROW 50010, N'O cotă folosită nu se modifică; adăugați o cotă nouă cu „Valabil de la” și închideți-o pe cea veche.', 1;
    END;

    UPDATE v
    SET Code = r.Code, Name = r.Name, [Percent] = r.[Percent], Category = r.Category, ValidFrom = r.ValidFrom, ValidTo = r.ValidTo,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.VatRate AS v
    JOIN @Rows AS r ON r.Id = v.Id;

    IF EXISTS (SELECT 1 FROM @Rows AS r JOIN core.VatRate AS v ON v.Code = r.Code AND v.ValidFrom = r.ValidFrom WHERE r.Id IS NULL)
        THROW 50018, N'Există deja o cotă cu același cod și aceeași dată de început.', 1;

    INSERT INTO core.VatRate (Code, Name, [Percent], Category, ValidFrom, ValidTo, CreatedBy)
    SELECT r.Code, r.Name, r.[Percent], r.Category, r.ValidFrom, r.ValidTo, @UserId
    FROM @Rows AS r
    WHERE r.Id IS NULL;

    IF EXISTS (
        SELECT 1 FROM core.VatRate AS a
        JOIN core.VatRate AS b ON b.Code = a.Code AND b.Id > a.Id
        WHERE a.ValidFrom <= COALESCE(b.ValidTo, '9999-12-31') AND b.ValidFrom <= COALESCE(a.ValidTo, '9999-12-31'))
        THROW 50021, N'Perioadele de valabilitate ale aceluiași cod de cotă se suprapun.', 1;

    SELECT COUNT(*) FROM @Rows;
END;
