CREATE OR ALTER PROCEDURE fin.usp_PostingModelVariant_Update
    @Id              int,
    @Priority        int,
    @Name            nvarchar(200),
    @RequiredFlags   nvarchar(200),
    @ForbiddenFlags  nvarchar(200),
    @PartnerKind     tinyint,
    @DocumentType    varchar(50),
    @ValidTo         date,
    @EffectiveFrom   date,
    @RowVersion      binary(8),
    @UserId          int
AS
BEGIN
    -- Conditiile unei variante (C2 3.2, macheta c2-03). Fara @EffectiveFrom se modifica pe loc (varianta nefolosita, sau corectura acceptata).
    -- Cu @EffectiveFrom se creeaza o versiune noua (PreviousVariantId = @Id) cu aceleasi linii si conditiile noi, valabila de la acea data, iar
    -- versiunea veche se inchide in ziua dinainte: notele scrise raman legate de versiunea care le-a produs. Data trebuie sa fie dupa inceputul
    -- versiunii vechi si cel mult la sfarsitul ei (51862). RowVersion (51842); prioritatea unica pe model si data de inceput (51858).
    -- Intoarce Id si RowVersion ale variantei rezultate (aceeasi sau versiunea noua).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;

    DECLARE @ModelId int, @ValidFrom date, @OldValidTo date, @IsActive bit;
    SELECT @ModelId = ModelId, @ValidFrom = ValidFrom, @OldValidTo = ValidTo, @IsActive = IsActive
    FROM fin.PostingModelVariant WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND RowVersion = @RowVersion;
    IF @ModelId IS NULL
        THROW 51842, N'Varianta a fost modificată între timp sau nu există.', 1;

    DECLARE @Start date = ISNULL(@EffectiveFrom, @ValidFrom);
    IF @EffectiveFrom IS NOT NULL AND (@EffectiveFrom <= @ValidFrom OR (@OldValidTo IS NOT NULL AND @EffectiveFrom > @OldValidTo))
        THROW 51862, N'Data versiunii noi trebuie să fie după începutul variantei și cel mult la sfârșitul ei.', 1;
    IF @ValidTo IS NOT NULL AND @ValidTo < @Start
        THROW 51862, N'Sfârșitul valabilității nu poate fi înaintea începutului.', 1;

    IF EXISTS (SELECT 1 FROM fin.PostingModelVariant WITH (UPDLOCK, HOLDLOCK)
               WHERE ModelId = @ModelId AND Priority = @Priority AND ValidFrom = @Start AND Id <> @Id)
        THROW 51858, N'Modelul are deja o variantă cu această prioritate de la aceeași dată.', 1;

    DECLARE @Result int = @Id;
    IF @EffectiveFrom IS NULL
    BEGIN
        UPDATE fin.PostingModelVariant
        SET Priority = @Priority, Name = @Name, RequiredFlags = NULLIF(@RequiredFlags, N''), ForbiddenFlags = NULLIF(@ForbiddenFlags, N''),
            PartnerKind = @PartnerKind, DocumentType = NULLIF(@DocumentType, ''), ValidTo = @ValidTo, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END
    ELSE
    BEGIN
        UPDATE fin.PostingModelVariant SET ValidTo = DATEADD(DAY, -1, @EffectiveFrom), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

        DECLARE @Out TABLE (Id int);
        INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, PartnerKind, DocumentType, ValidFrom, ValidTo, IsActive,
            PreviousVariantId, CreatedBy)
        OUTPUT inserted.Id INTO @Out
        VALUES (@ModelId, @Priority, @Name, NULLIF(@RequiredFlags, N''), NULLIF(@ForbiddenFlags, N''), @PartnerKind, NULLIF(@DocumentType, ''), @EffectiveFrom,
            @ValidTo, @IsActive, @Id, @UserId);
        SET @Result = (SELECT Id FROM @Out);

        INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterVatCategory, FilterOperationTypeCode, Side, Sign, AccountKey, DefaultAccountId,
            CopyDimensions, GroupBy, DescriptionTemplate)
        SELECT @Result, LineNumber, Component, FilterVatCategory, FilterOperationTypeCode, Side, Sign, AccountKey, DefaultAccountId, CopyDimensions, GroupBy,
            DescriptionTemplate
        FROM fin.PostingModelLine WHERE VariantId = @Id;
    END;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM fin.PostingModelVariant WHERE Id = @Result;
END;
