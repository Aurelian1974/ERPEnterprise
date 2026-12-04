CREATE OR ALTER PROCEDURE sales.usp_PriceListLine_Save
    @CompanyId     int,
    @PriceListId   int,
    @Id            bigint = NULL,
    @ItemVariantId int = NULL,
    @ItemId        int = NULL,
    @MinQty        decimal(19,6),
    @Price         decimal(19,6),
    @MinPrice      decimal(19,6) = NULL,
    @ValidFrom     date,
    @ValidTo       date = NULL,
    @IsTemporary   bit,
    @ReasonCodeId  int = NULL,
    @Notes         nvarchar(300) = NULL,
    @Delete        bit = 0,
    @Today         date,
    @RowVersion    binary(8) = NULL,
    @UserId        int
AS
BEGIN
    -- O linie de lista scrisa direct (02.03, V2 3.1, regula 4). Pe o lista cu aprobare preturile se schimba prin modificare de pret, iar o linie in vigoare
    -- (sau din trecut) nu se modifica si nu se sterge; nici una noua nu incepe in trecut (52105). Exact o tinta (52104); lista cu amanuntul fara praguri
    -- (52107). Linia permanenta n-are sfarsit scris: sfarsitul ei e ziua dinaintea urmatoarei linii permanente pe aceeasi tinta si prag (recalculat aici).
    -- Linia temporara are sfarsit, nu se suprapune cu alta temporara pe aceeasi tinta si prag si nu incepe inaintea primei linii permanente a tintei
    -- (52119). Dublura (52101); referinta invalida (52018); date invalide (52019); lipsa (52020); versiune diferita (52017).
    -- Intoarce linia salvata (Id, RowVersion, tinta, prag, pret, perioada, felul listei); la stergere versiunea e goala.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Kind tinyint, @RequiresApproval bit, @Active bit;
    SELECT @Kind = Kind, @RequiresApproval = RequiresApproval, @Active = IsActive FROM sales.PriceList WHERE Id = @PriceListId AND CompanyId = @CompanyId;
    IF @Kind IS NULL
        THROW 52020, N'Lista de prețuri nu există în firmă.', 1;
    IF @RequiresApproval = 1
        THROW 52105, N'Lista cere aprobare: prețurile ei se schimbă printr-o modificare de preț aprobată.', 1;
    IF @Active = 0
        THROW 52019, N'Lista de prețuri este inactivă.', 1;

    BEGIN TRANSACTION;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @OldFrom date, @OldVariant int, @OldItem int, @OldMinQty decimal(19,6), @OldTemporary bit;
        SELECT @OldFrom = ValidFrom, @OldVariant = ItemVariantId, @OldItem = ItemId, @OldMinQty = MinQty, @OldTemporary = IsTemporary
        FROM sales.PriceListLine WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND PriceListId = @PriceListId;
        IF @OldFrom IS NULL
            THROW 52020, N'Linia nu există pe listă.', 1;
        IF @OldFrom <= @Today
            THROW 52105, N'Linia e deja în vigoare: nu se modifică și nu se șterge; adăugați o linie nouă de la o dată viitoare.', 1;

        -- Tinta, pragul si felul liniei raman; se schimba pretul, perioada, motivul si nota.
        SELECT @ItemVariantId = @OldVariant, @ItemId = @OldItem, @MinQty = @OldMinQty, @IsTemporary = @OldTemporary;
    END;

    IF @Delete = 0
    BEGIN
        IF (@ItemVariantId IS NULL AND @ItemId IS NULL) OR (@ItemVariantId IS NOT NULL AND @ItemId IS NOT NULL)
            THROW 52104, N'Linia are exact o țintă: o variantă sau un model.', 1;
        IF @ItemVariantId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ItemVariant WHERE Id = @ItemVariantId)
            THROW 52018, N'Varianta nu există.', 1;
        IF @ItemId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Item WHERE Id = @ItemId)
            THROW 52018, N'Articolul nu există.', 1;
        IF @ReasonCodeId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Id = @ReasonCodeId AND Kind = 6 AND IsActive = 1)
            THROW 52018, N'Motivul nu există sau nu e un motiv de preț.', 1;
        IF ISNULL(@MinQty, -1) < 0 OR ISNULL(@Price, -1) < 0 OR @MinPrice < 0 OR @ValidFrom IS NULL
           OR (@IsTemporary = 1 AND (@ValidTo IS NULL OR @ValidTo < @ValidFrom))
            THROW 52019, N'Linia nu e validă: prețul și pragul nu sunt negative, iar linia temporară are sfârșit, după început.', 1;
        IF @Kind = 2 AND @MinQty > 0
            THROW 52107, N'Lista cu amănuntul nu are praguri de cantitate.', 1;
        IF @ValidFrom < @Today
            THROW 52105, N'Prețurile nu se scriu în trecut: linia începe azi sau mai târziu.', 1;
    END;

    IF @IsTemporary = 0
        SET @ValidTo = NULL;

    DECLARE @TargetKey bigint = CONVERT(bigint, ISNULL(@ItemVariantId, 0)) * 4294967296 + CONVERT(bigint, ISNULL(@ItemId, 0));

    IF @Delete = 0 AND EXISTS (SELECT 1 FROM sales.PriceListLine WITH (UPDLOCK, HOLDLOCK)
                               WHERE PriceListId = @PriceListId AND TargetKey = @TargetKey AND MinQty = @MinQty AND ValidFrom = @ValidFrom
                                 AND IsTemporary = @IsTemporary AND (@Id IS NULL OR Id <> @Id))
        THROW 52101, N'Există deja o linie pe această țintă și acest prag, de la aceeași dată.', 1;

    IF @Delete = 0 AND @IsTemporary = 1
    BEGIN
        IF EXISTS (SELECT 1 FROM sales.PriceListLine WITH (UPDLOCK, HOLDLOCK)
                   WHERE PriceListId = @PriceListId AND TargetKey = @TargetKey AND MinQty = @MinQty AND IsTemporary = 1 AND (@Id IS NULL OR Id <> @Id)
                     AND ValidFrom <= @ValidTo AND ValidTo >= @ValidFrom)
            THROW 52119, N'Perioada se suprapune cu altă linie temporară pe aceeași țintă și prag.', 1;
        IF NOT EXISTS (SELECT 1 FROM sales.PriceListLine WHERE PriceListId = @PriceListId AND TargetKey = @TargetKey AND IsTemporary = 0 AND ValidFrom <= @ValidFrom)
            THROW 52119, N'Linia temporară nu poate începe înaintea primei linii permanente a țintei: după ea prețul trebuie să revină la unul permanent.', 1;
    END;

    DECLARE @Rows int = 1;
    IF @Delete = 1
    BEGIN
        DELETE FROM sales.PriceListLine WHERE Id = @Id AND RowVersion = @RowVersion;
        SET @Rows = @@ROWCOUNT;
    END
    ELSE IF @Id IS NULL
    BEGIN
        INSERT INTO sales.PriceListLine (PriceListId, ItemVariantId, ItemId, MinQty, Price, MinPrice, ValidFrom, ValidTo, IsTemporary, ReasonCodeId, Notes, CreatedBy)
        VALUES (@PriceListId, @ItemVariantId, @ItemId, @MinQty, @Price, @MinPrice, @ValidFrom, @ValidTo, @IsTemporary, @ReasonCodeId, @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE sales.PriceListLine
        SET Price = @Price, MinPrice = @MinPrice, ValidFrom = @ValidFrom, ValidTo = @ValidTo, ReasonCodeId = @ReasonCodeId, Notes = @Notes,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;
        SET @Rows = @@ROWCOUNT;
    END;

    IF @Rows = 0
        THROW 52017, N'Linia a fost modificată de alt utilizator; reîncărcați datele.', 1;

    -- Sfarsitul liniilor permanente ale tintei si pragului: ziua dinaintea urmatoarei linii permanente.
    IF @IsTemporary = 0
        WITH Chain AS (
            SELECT ValidTo, ModifiedAt, ModifiedBy, LEAD(ValidFrom) OVER (ORDER BY ValidFrom) AS NextFrom
            FROM sales.PriceListLine
            WHERE PriceListId = @PriceListId AND TargetKey = @TargetKey AND MinQty = @MinQty AND IsTemporary = 0
        )
        UPDATE Chain SET ValidTo = DATEADD(day, -1, NextFrom), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE ISNULL(ValidTo, '99991231') <> ISNULL(DATEADD(day, -1, NextFrom), '99991231');

    COMMIT TRANSACTION;

    IF @Delete = 1
        SELECT CAST(@Id AS bigint) AS Id, CAST(0x AS binary(8)) AS RowVersion, @ItemVariantId AS ItemVariantId, @ItemId AS ItemId, @MinQty AS MinQty,
               CAST(0 AS decimal(19,6)) AS Price, @OldFrom AS ValidFrom, CAST(NULL AS date) AS ValidTo, @IsTemporary AS IsTemporary, @Kind AS Kind;
    ELSE
        SELECT Id, RowVersion, ItemVariantId, ItemId, MinQty, Price, ValidFrom, ValidTo, IsTemporary, @Kind AS Kind FROM sales.PriceListLine WHERE Id = @Id;
END;
