CREATE OR ALTER PROCEDURE core.usp_ItemFamily_Save
    @Id                  int = NULL,
    @Code                nvarchar(30),
    @Name                nvarchar(120),
    @CnCode              varchar(8) = NULL,
    @IsActive            bit,
    @Axis1AttributeId    int = NULL,
    @Axis2AttributeId    int = NULL,
    @Axis3AttributeId    int = NULL,
    @VariantCreationMode tinyint = 1,
    @CollapseSingleGroup bit = 0,
    @NameTemplate        nvarchar(250) = NULL,
    @SkuTemplate         nvarchar(100) = NULL,
    @Attributes          core.FamilyAttributeList READONLY,
    @StockLevels         core.FamilyStockLevelList READONLY,
    @Defaults            core.SlotValueList READONLY,
    @RowVersion          binary(8) = NULL,
    @UserId              int
AS
BEGIN
    -- Familia de articole (02.01, 3.3.1; A3): cod unic fara diferenta de majuscule (50071); codul NC8 din nomenclatorul in vigoare (50051); schimbarea lui se aplica
    -- articolelor care il urmeaza (Achizitii A6 3.6). Axele sunt atribute active de tip lista (cel mult 3, fara repetari); atributele familiei au cod de sablon unic;
    -- nivelurile arborelui de stoc (1..3, fara goluri) trimit la sloturi cu axa; valorile implicite apartin listei axei, iar una nou pusa
    -- trebuie sa fie activa (cea dezactivata dupa ce a intrat ramane). Sabloanele folosesc numai jetoane cunoscute (50081).
    -- Dupa prima utilizare a unei variante, familia e blocata (LockedAt): axele si atributele existente nu se mai schimba (50080). O familie cu articole active nu se dezactiveaza (50074).
    -- Cifrele (SP-29): CnCode.Kind 5 = codul NC8; ItemAttributeDefinition.DataType 3 = valoare din lista; Slot 1, 2, 3 = axele, in ordinea
    -- Axis1-Axis3AttributeId; nivelul de stoc: Source 1 = grupa valorii, la adancimea GroupDepth, 2 = valoarea insasi; VariantCreationMode 1 = la
    -- prima utilizare, 2 = imediat.
    -- Intoarce Id, RowVersion si numarul articolelor actualizate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM core.ItemFamily WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 50071, N'Codul familiei există deja.', 1;

    -- Versiunea se verifica inaintea regulilor care lasa ce are deja familia (codul NC8, axele, atributele, valorile implicite): pe una depasita, ce a scos
    -- intre timp un coleg ar parea nou pus. Randul ramane blocat pana la sfarsitul tranzactiei.
    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Current binary(8);
        SELECT @Current = RowVersion FROM core.ItemFamily WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id;
        IF @Current IS NULL
            THROW 50072, N'Familia nu există.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 50073, N'Familia a fost modificată de alt utilizator; reîncărcați datele.', 1;
    END;

    IF @CnCode IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM core.CnCode WHERE Code = @CnCode AND Kind = 5 AND ValidTo IS NULL)
       AND NOT EXISTS (SELECT 1 FROM core.ItemFamily WHERE Id = @Id AND CnCode = @CnCode)
        THROW 50051, N'Codul NC8 nu există în nomenclatorul în vigoare.', 1;

    IF @VariantCreationMode NOT IN (1, 2)
        THROW 50021, N'Modul de creare a variantelor este 1 (la prima utilizare) sau 2 (imediat).', 1;

    -- Axe: atribute de tip lista, active (sau deja ale familiei), distincte, fara gol intre sloturi.
    IF (@Axis2AttributeId IS NOT NULL AND @Axis1AttributeId IS NULL) OR (@Axis3AttributeId IS NOT NULL AND @Axis2AttributeId IS NULL)
       OR (@Axis2AttributeId IS NOT NULL AND @Axis2AttributeId = @Axis1AttributeId)
       OR (@Axis3AttributeId IS NOT NULL AND @Axis3AttributeId IN (@Axis1AttributeId, @Axis2AttributeId))
        THROW 50021, N'Axele sunt distincte și se completează în ordine (1, 2, 3).', 1;
    IF EXISTS (SELECT 1 FROM (VALUES (@Axis1AttributeId), (@Axis2AttributeId), (@Axis3AttributeId)) AS x (AttributeId)
               WHERE x.AttributeId IS NOT NULL
                 AND NOT EXISTS (SELECT 1 FROM core.ItemAttributeDefinition AS d WHERE d.Id = x.AttributeId AND d.DataType = 3
                                 AND (d.IsActive = 1 OR EXISTS (SELECT 1 FROM core.ItemFamily AS f WHERE f.Id = @Id AND x.AttributeId IN (f.Axis1AttributeId, f.Axis2AttributeId, f.Axis3AttributeId)))))
        THROW 50021, N'O axă trebuie să fie un atribut activ de tip listă.', 1;

    IF EXISTS (SELECT 1 FROM @Attributes AS a WHERE NOT EXISTS (SELECT 1 FROM core.ItemAttributeDefinition AS d WHERE d.Id = a.AttributeId
                                                                AND (d.IsActive = 1 OR EXISTS (SELECT 1 FROM core.ItemFamilyAttribute AS fa WHERE fa.ItemFamilyId = @Id AND fa.AttributeId = a.AttributeId))))
       OR EXISTS (SELECT 1 FROM @Attributes WHERE AttributeId IN (@Axis1AttributeId, @Axis2AttributeId, @Axis3AttributeId))
       OR EXISTS (SELECT TemplateCode FROM @Attributes GROUP BY TemplateCode HAVING COUNT(*) > 1)
       OR EXISTS (SELECT 1 FROM @Attributes WHERE TemplateCode NOT LIKE N'[A-Za-z]%' OR TemplateCode LIKE N'%[^A-Za-z0-9_]%' OR UPPER(TemplateCode) IN (N'ITEM', N'AX1', N'AX2', N'AX3'))
        THROW 50021, N'Atributele familiei: existente, active, diferite de axe, cu cod de șablon unic (litere, cifre, „_”; nu ITEM/AX1-AX3).', 1;

    DECLARE @Slots TABLE (Slot tinyint PRIMARY KEY, AttributeId int NOT NULL, ValueListId int NOT NULL);
    INSERT INTO @Slots (Slot, AttributeId, ValueListId)
    SELECT x.Slot, x.AttributeId, d.ValueListId
    FROM (VALUES (CAST(1 AS tinyint), @Axis1AttributeId), (CAST(2 AS tinyint), @Axis2AttributeId), (CAST(3 AS tinyint), @Axis3AttributeId)) AS x (Slot, AttributeId)
    JOIN core.ItemAttributeDefinition AS d ON d.Id = x.AttributeId
    WHERE x.AttributeId IS NOT NULL;

    IF EXISTS (SELECT 1 FROM @StockLevels AS s WHERE NOT EXISTS (SELECT 1 FROM @Slots AS sl WHERE sl.Slot = s.Slot) OR s.Source NOT IN (1, 2)
                                                  OR (s.Source = 1 AND s.GroupDepth NOT BETWEEN 1 AND 3) OR (s.Source = 2 AND s.GroupDepth IS NOT NULL))
       OR EXISTS (SELECT 1 FROM @StockLevels WHERE [Level] > (SELECT COUNT(*) FROM @StockLevels))
        THROW 50021, N'Nivelurile arborelui de stoc: 1..3 fără goluri, pe sloturi cu axă; grupă cu adâncime 1–3 sau valoare.', 1;

    IF EXISTS (SELECT 1 FROM @Defaults AS d WHERE NOT EXISTS (SELECT 1 FROM @Slots AS sl JOIN core.ValueListValue AS v ON v.ValueListId = sl.ValueListId AND v.Id = d.ValueId WHERE sl.Slot = d.Slot))
        THROW 50021, N'O valoare implicită nu aparține listei axei din slotul ei.', 1;
    IF EXISTS (SELECT 1 FROM @Defaults AS d JOIN core.ValueListValue AS v ON v.Id = d.ValueId
               WHERE v.IsActive = 0 AND NOT EXISTS (SELECT 1 FROM core.ItemFamilyDefaultValue AS o WHERE o.ItemFamilyId = @Id AND o.ValueId = d.ValueId))
        THROW 50021, N'O valoare implicită nouă este inactivă.', 1;

    -- Sabloane: numai jetoane cunoscute.
    DECLARE @Known TABLE (Token nvarchar(40) PRIMARY KEY);
    INSERT INTO @Known (Token) VALUES (N'{ITEM}'), (N'{AX1}'), (N'{AX2}'), (N'{AX3}');
    INSERT INTO @Known (Token) SELECT N'{' + TemplateCode + N'}' FROM @Attributes;
    DECLARE @Pos int, @Close int, @Tpl nvarchar(250), @Which tinyint = 1;
    WHILE @Which <= 2
    BEGIN
        SET @Tpl = CASE WHEN @Which = 1 THEN @NameTemplate ELSE @SkuTemplate END;
        SET @Pos = CHARINDEX(N'{', COALESCE(@Tpl, N''));
        WHILE @Pos > 0
        BEGIN
            SET @Close = CHARINDEX(N'}', @Tpl, @Pos);
            IF @Close = 0 OR NOT EXISTS (SELECT 1 FROM @Known WHERE Token = SUBSTRING(@Tpl, @Pos, @Close - @Pos + 1))
                THROW 50081, N'Șablonul conține un jeton necunoscut sau neînchis.', 1;
            SET @Pos = CHARINDEX(N'{', @Tpl, @Close);
        END;
        SET @Which += 1;
    END;

    DECLARE @Updated int = 0;
    IF @Id IS NULL
    BEGIN
        INSERT INTO core.ItemFamily (Code, Name, CnCode, IsActive, CreatedBy, Axis1AttributeId, Axis2AttributeId, Axis3AttributeId, VariantCreationMode, CollapseSingleGroup, NameTemplate, SkuTemplate)
        VALUES (@Code, @Name, @CnCode, @IsActive, @UserId, @Axis1AttributeId, @Axis2AttributeId, @Axis3AttributeId, @VariantCreationMode, @CollapseSingleGroup, @NameTemplate, @SkuTemplate);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @OldCn varchar(8), @Locked datetime2(3), @O1 int, @O2 int, @O3 int;
        SELECT @OldCn = CnCode, @Locked = LockedAt, @O1 = Axis1AttributeId, @O2 = Axis2AttributeId, @O3 = Axis3AttributeId FROM core.ItemFamily WHERE Id = @Id;
        IF @IsActive = 0 AND EXISTS (SELECT 1 FROM core.Item WHERE ItemFamilyId = @Id AND IsActive = 1)
            THROW 50074, N'Familia are articole active; mutați-le întâi în altă familie.', 1;

        IF ISNULL(@O1, 0) <> ISNULL(@Axis1AttributeId, 0) OR ISNULL(@O2, 0) <> ISNULL(@Axis2AttributeId, 0) OR ISNULL(@O3, 0) <> ISNULL(@Axis3AttributeId, 0)
        BEGIN
            IF @Locked IS NOT NULL OR EXISTS (SELECT 1 FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId
                                              WHERE i.ItemFamilyId = @Id AND (v.Axis1ValueId IS NOT NULL OR v.Axis2ValueId IS NOT NULL OR v.Axis3ValueId IS NOT NULL))
                THROW 50080, N'Familia are variante create; axele nu se mai schimbă.', 1;
        END;
        IF @Locked IS NOT NULL AND EXISTS (SELECT 1 FROM core.ItemFamilyAttribute AS fa
                                           WHERE fa.ItemFamilyId = @Id AND NOT EXISTS (SELECT 1 FROM @Attributes AS a WHERE a.AttributeId = fa.AttributeId AND a.TemplateCode = fa.TemplateCode))
            THROW 50080, N'Familia e folosită; atributele existente nu se șterg și nu își schimbă codul de șablon.', 1;

        UPDATE core.ItemFamily
        SET Code = @Code, Name = @Name, CnCode = @CnCode, IsActive = @IsActive, Axis1AttributeId = @Axis1AttributeId, Axis2AttributeId = @Axis2AttributeId,
            Axis3AttributeId = @Axis3AttributeId, VariantCreationMode = @VariantCreationMode, CollapseSingleGroup = @CollapseSingleGroup,
            NameTemplate = @NameTemplate, SkuTemplate = @SkuTemplate, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        IF ISNULL(@OldCn, '') <> ISNULL(@CnCode, '')
        BEGIN
            UPDATE core.Item SET CnCode = @CnCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE ItemFamilyId = @Id AND CnCodeOverridden = 0 AND ISNULL(CnCode, '') <> ISNULL(@CnCode, '');
            SET @Updated = @@ROWCOUNT;
        END;
    END;

    DELETE FROM core.ItemFamilyAttribute WHERE ItemFamilyId = @Id;
    INSERT INTO core.ItemFamilyAttribute (ItemFamilyId, AttributeId, SortOrder, IsRequired, TemplateCode) SELECT @Id, AttributeId, SortOrder, IsRequired, TemplateCode FROM @Attributes;
    DELETE FROM core.ItemFamilyStockLevel WHERE ItemFamilyId = @Id;
    INSERT INTO core.ItemFamilyStockLevel (ItemFamilyId, [Level], Slot, Source, GroupDepth) SELECT @Id, [Level], Slot, Source, GroupDepth FROM @StockLevels;
    DELETE FROM core.ItemFamilyDefaultValue WHERE ItemFamilyId = @Id;
    INSERT INTO core.ItemFamilyDefaultValue (ItemFamilyId, Slot, ValueId) SELECT @Id, Slot, ValueId FROM @Defaults;

    SELECT Id, RowVersion, @Updated AS UpdatedItems FROM core.ItemFamily WHERE Id = @Id;
END;
