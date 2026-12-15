CREATE OR ALTER PROCEDURE core.usp_ItemVariant_Ensure
    @ItemId int,
    @Value1 int = NULL,
    @Value2 int = NULL,
    @Value3 int = NULL,
    @UserId int
AS
BEGIN
    -- Varianta articolului pentru combinatia de valori (02.01, 3.3.1): o intoarce pe cea existenta sau o creeaza pe loc (modul „la prima utilizare”). Valorile trebuie sa
    -- fie permise pe model (50083) si sa corespunda axelor familiei (50083). Fara axe: varianta implicita a articolului. SKU-ul si denumirea vin din sabloanele familiei;
    -- un SKU deja luat e eroare (50018). Intoarce VariantId, IsActive si Created.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @F int, @A1 int, @A2 int, @A3 int, @NameT nvarchar(250), @SkuT nvarchar(100);
    SELECT @F = i.ItemFamilyId, @A1 = f.Axis1AttributeId, @A2 = f.Axis2AttributeId, @A3 = f.Axis3AttributeId, @NameT = f.NameTemplate, @SkuT = f.SkuTemplate
    FROM core.Item AS i WITH (UPDLOCK, HOLDLOCK) LEFT JOIN core.ItemFamily AS f ON f.Id = i.ItemFamilyId WHERE i.Id = @ItemId;
    IF @@ROWCOUNT = 0
        THROW 50027, N'Articolul nu există.', 1;

    IF (@Value1 IS NOT NULL AND @A1 IS NULL) OR (@Value2 IS NOT NULL AND @A2 IS NULL) OR (@Value3 IS NOT NULL AND @A3 IS NULL)
       OR (@A1 IS NOT NULL AND @Value1 IS NULL) OR (@A2 IS NOT NULL AND @Value2 IS NULL) OR (@A3 IS NOT NULL AND @Value3 IS NULL)
        THROW 50083, N'Valorile date nu corespund axelor familiei articolului.', 1;
    IF EXISTS (SELECT 1 FROM (VALUES (CAST(1 AS tinyint), @Value1), (2, @Value2), (3, @Value3)) AS x (Slot, ValueId)
               WHERE x.ValueId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ItemAllowedValue AS a JOIN core.ValueListValue AS v ON v.Id = a.ValueId AND v.IsActive = 1
                                                           WHERE a.ItemId = @ItemId AND a.Slot = x.Slot AND a.ValueId = x.ValueId))
        THROW 50083, N'O valoare nu este permisă pe modelul acestui articol.', 1;

    DECLARE @Id int, @Active bit;
    SELECT @Id = Id, @Active = IsActive FROM core.ItemVariant
    WHERE ItemId = @ItemId AND ISNULL(Axis1ValueId, 0) = ISNULL(@Value1, 0) AND ISNULL(Axis2ValueId, 0) = ISNULL(@Value2, 0) AND ISNULL(Axis3ValueId, 0) = ISNULL(@Value3, 0);
    IF @Id IS NOT NULL
    BEGIN
        SELECT @Id AS VariantId, @Active AS IsActive, CAST(0 AS bit) AS Created;
        RETURN;
    END;

    -- Varianta implicita (fara valori de axa) face loc primei variante cu valori, daca nu are coduri de bare, stoc sau miscari.
    -- SP-27, exceptie: stergerea e o incercare; referintele din alte module (eroarea 547) nu se pot verifica din core. XACT_ABORT e oprit numai pe durata ei,
    -- ca eroarea prinsa sa nu compromita tranzactia apelantului (altfel scrierea urmatoare ar da 3930).
    IF EXISTS (SELECT 1 FROM core.ItemVariant WHERE ItemId = @ItemId AND Axis1ValueId IS NULL AND Axis2ValueId IS NULL AND Axis3ValueId IS NULL AND FirstUsedAt IS NULL)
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

    DECLARE @Code nvarchar(50) = core.fn_ItemVariantText(@SkuT, @ItemId, @Value1, @Value2, @Value3, 1);
    DECLARE @Name nvarchar(250) = core.fn_ItemVariantText(@NameT, @ItemId, @Value1, @Value2, @Value3, 0);
    IF EXISTS (SELECT 1 FROM core.ItemVariant WHERE CodeKey = UPPER(@Code))
        THROW 50018, N'SKU-ul variantei nou create există deja; schimbați șablonul de SKU sau codul variantei existente.', 1;

    INSERT INTO core.ItemVariant (ItemId, Code, Name, Axis1ValueId, Axis2ValueId, Axis3ValueId, IsActive, CreatedBy)
    VALUES (@ItemId, @Code, @Name, @Value1, @Value2, @Value3, 1, @UserId);
    SELECT CAST(SCOPE_IDENTITY() AS int) AS VariantId, CAST(1 AS bit) AS IsActive, CAST(1 AS bit) AS Created;
END;
