CREATE OR ALTER PROCEDURE core.usp_ItemVariant_Generate
    @ItemId int,
    @UserId int
AS
BEGIN
    -- Creeaza toate combinatiile lipsa din valorile permise pe slot (02.01, 3.3.1; modul „imediat” sau cerut din tab). Cel mult 500 de variante (50021); SKU-ul si
    -- denumirea vin din sabloanele familiei (SKU luat = 50018). Varianta implicita nefolosita, fara coduri de bare, face loc primelor variante. Intoarce numarul variantelor noi.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @A1 int, @A2 int, @A3 int, @NameT nvarchar(250), @SkuT nvarchar(100);
    SELECT @A1 = f.Axis1AttributeId, @A2 = f.Axis2AttributeId, @A3 = f.Axis3AttributeId, @NameT = f.NameTemplate, @SkuT = f.SkuTemplate
    FROM core.Item AS i WITH (UPDLOCK, HOLDLOCK) LEFT JOIN core.ItemFamily AS f ON f.Id = i.ItemFamilyId WHERE i.Id = @ItemId;
    IF @@ROWCOUNT = 0
        THROW 50027, N'Articolul nu există.', 1;
    IF @A1 IS NULL
    BEGIN
        SELECT 0 AS Created;
        RETURN;
    END;

    DECLARE @Combos TABLE (V1 int NOT NULL, V2 int NULL, V3 int NULL, Code nvarchar(50) NULL, Name nvarchar(250) NULL);
    INSERT INTO @Combos (V1, V2, V3)
    SELECT v1.ValueId, v2.ValueId, v3.ValueId
    FROM (SELECT a.ValueId FROM core.ItemAllowedValue AS a JOIN core.ValueListValue AS x ON x.Id = a.ValueId AND x.IsActive = 1 WHERE a.ItemId = @ItemId AND a.Slot = 1) AS v1
    LEFT JOIN (SELECT a.ValueId FROM core.ItemAllowedValue AS a JOIN core.ValueListValue AS x ON x.Id = a.ValueId AND x.IsActive = 1 WHERE a.ItemId = @ItemId AND a.Slot = 2 AND @A2 IS NOT NULL) AS v2 ON 1 = 1
    LEFT JOIN (SELECT a.ValueId FROM core.ItemAllowedValue AS a JOIN core.ValueListValue AS x ON x.Id = a.ValueId AND x.IsActive = 1 WHERE a.ItemId = @ItemId AND a.Slot = 3 AND @A3 IS NOT NULL) AS v3 ON 1 = 1
    WHERE (@A2 IS NULL OR v2.ValueId IS NOT NULL) AND (@A3 IS NULL OR v3.ValueId IS NOT NULL);

    DELETE c FROM @Combos AS c WHERE EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.ItemId = @ItemId AND v.Axis1ValueId = c.V1
        AND ISNULL(v.Axis2ValueId, 0) = ISNULL(c.V2, 0) AND ISNULL(v.Axis3ValueId, 0) = ISNULL(c.V3, 0));
    IF (SELECT COUNT(*) FROM @Combos) > 500
        THROW 50021, N'Combinațiile permise ar crea peste 500 de variante; restrângeți valorile permise.', 1;

    -- SP-27, exceptie: stergerea e o incercare; referintele din alte module (eroarea 547) nu se pot verifica din core. XACT_ABORT e oprit numai pe durata ei,
    -- ca eroarea prinsa sa nu compromita tranzactia apelantului (altfel scrierea urmatoare ar da 3930).
    IF EXISTS (SELECT 1 FROM @Combos) AND EXISTS (SELECT 1 FROM core.ItemVariant WHERE ItemId = @ItemId AND Axis1ValueId IS NULL AND Axis2ValueId IS NULL AND Axis3ValueId IS NULL AND FirstUsedAt IS NULL)
    BEGIN
        SET XACT_ABORT OFF;
        BEGIN TRY
            DELETE FROM core.ItemVariant WHERE ItemId = @ItemId AND Axis1ValueId IS NULL AND Axis2ValueId IS NULL AND Axis3ValueId IS NULL AND FirstUsedAt IS NULL;
        END TRY
        BEGIN CATCH
            IF ERROR_NUMBER() <> 547
            BEGIN
                SET XACT_ABORT ON;
                THROW;
            END;
        END CATCH;
        SET XACT_ABORT ON;
    END;

    UPDATE @Combos SET Code = core.fn_ItemVariantText(@SkuT, @ItemId, V1, V2, V3, 1), Name = core.fn_ItemVariantText(@NameT, @ItemId, V1, V2, V3, 0);
    IF EXISTS (SELECT 1 FROM @Combos AS c JOIN core.ItemVariant AS v ON v.CodeKey = UPPER(c.Code))
       OR EXISTS (SELECT UPPER(Code) FROM @Combos GROUP BY UPPER(Code) HAVING COUNT(*) > 1)
        THROW 50018, N'O variantă nouă ar avea un SKU deja folosit; schimbați șablonul de SKU.', 1;

    INSERT INTO core.ItemVariant (ItemId, Code, Name, Axis1ValueId, Axis2ValueId, Axis3ValueId, IsActive, CreatedBy)
    SELECT @ItemId, Code, Name, V1, V2, V3, 1, @UserId FROM @Combos;
    SELECT COUNT(*) AS Created FROM @Combos;
END;
