CREATE OR ALTER PROCEDURE sales.usp_RebateAgreement_Save
    @CompanyId     int,
    @Id            int = NULL,
    @Code          nvarchar(20),
    @Name          nvarchar(100),
    @PartnerId     int,
    @PeriodKind    tinyint,
    @Basis         tinyint,
    @IsRetroactive bit,
    @ValidFrom     date,
    @ValidTo       date,
    @Notes         nvarchar(500) = NULL,
    @Targets       sales.DiscountTargetList READONLY,
    @Tiers         sales.DiscountTierList READONLY,
    @RowVersion    binary(8) = NULL,
    @UserId        int
AS
BEGIN
    -- Acordul de rabat pe rulaj (02.03, V2 3.11), in tranzactia apelantului: antetul, conditiile pe articol (9 varianta, 10 model, 13 grupa) si pragurile se
    -- rescriu impreuna. Acordul nou e ciorna. Date invalide (52117): perioada sau baza in afara listei, valabilitate inversa, fara praguri, procent in
    -- afara 0–100, conditie de alt tip, acord incheiat. Acordul cu deconturi isi pastreaza clientul, perioada, baza si inceputul. Cod duplicat, fara
    -- diferenta de majuscule (52021); referinte inexistente (52018); lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF ISNULL(@PeriodKind, 0) NOT IN (1, 2, 3) OR ISNULL(@Basis, 0) NOT IN (1, 2) OR @ValidFrom IS NULL OR @ValidTo IS NULL OR @ValidTo < @ValidFrom
        THROW 52117, N'Acordul de rabat are perioada, baza sau valabilitatea greșită.', 1;
    IF NOT EXISTS (SELECT 1 FROM @Tiers)
        THROW 52117, N'Acordul de rabat are cel puțin un prag.', 1;
    IF EXISTS (SELECT 1 FROM @Tiers WHERE Threshold < 0 OR [Value] < 0 OR [Value] > 100)
        THROW 52117, N'Pragurile au valoarea de la zero în sus și procentul între 0 și 100.', 1;
    IF EXISTS (SELECT 1 FROM @Targets WHERE TargetKind NOT IN (9, 10, 13))
        THROW 52117, N'Condițiile acordului de rabat sunt pe variantă, model sau grupă de articole.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId)
        THROW 52018, N'Clientul acordului nu există.', 1;
    IF EXISTS (SELECT 1 FROM @Targets AS t WHERE
               (t.TargetKind = 9 AND NOT EXISTS (SELECT 1 FROM core.ItemVariant AS x WHERE x.Id = t.TargetId))
            OR (t.TargetKind = 10 AND NOT EXISTS (SELECT 1 FROM core.Item AS x WHERE x.Id = t.TargetId))
            OR (t.TargetKind = 13 AND NOT EXISTS (SELECT 1 FROM core.ItemGroup AS x WHERE x.Id = t.TargetId)))
        THROW 52018, N'O condiție a acordului trimite la un articol sau o grupă care nu există.', 1;
    IF EXISTS (SELECT 1 FROM sales.RebateAgreement WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 52021, N'Există deja un acord de rabat cu acest cod.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.RebateAgreement (CompanyId, Code, Name, PartnerId, PeriodKind, Basis, IsRetroactive, ValidFrom, ValidTo, Notes, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @PartnerId, @PeriodKind, @Basis, @IsRetroactive, @ValidFrom, @ValidTo, @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Current binary(8), @Status tinyint, @OldPartner int, @OldKind tinyint, @OldBasis tinyint, @OldFrom date;
        SELECT @Current = RowVersion, @Status = [Status], @OldPartner = PartnerId, @OldKind = PeriodKind, @OldBasis = Basis, @OldFrom = ValidFrom
        FROM sales.RebateAgreement WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Current IS NULL
            THROW 52020, N'Acordul de rabat nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Acordul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
        IF @Status = 3
            THROW 52117, N'Acordul încheiat nu se mai modifică.', 1;
        IF EXISTS (SELECT 1 FROM sales.RebateSettlement WHERE AgreementId = @Id)
           AND (@OldPartner <> @PartnerId OR @OldKind <> @PeriodKind OR @OldBasis <> @Basis OR @OldFrom <> @ValidFrom)
            THROW 52117, N'Acordul are deconturi: clientul, perioada, baza și începutul nu se mai schimbă.', 1;

        UPDATE sales.RebateAgreement
        SET Code = @Code, Name = @Name, PartnerId = @PartnerId, PeriodKind = @PeriodKind, Basis = @Basis, IsRetroactive = @IsRetroactive, ValidFrom = @ValidFrom,
            ValidTo = @ValidTo, Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
        DELETE FROM sales.RebateAgreementTarget WHERE AgreementId = @Id;
        DELETE FROM sales.RebateTier WHERE AgreementId = @Id;
    END;

    INSERT INTO sales.RebateAgreementTarget (AgreementId, TargetKind, TargetId, IsExcluded) SELECT @Id, TargetKind, TargetId, IsExcluded FROM @Targets;
    INSERT INTO sales.RebateTier (AgreementId, Threshold, Pct) SELECT @Id, Threshold, [Value] FROM @Tiers;

    SELECT Id, RowVersion FROM sales.RebateAgreement WHERE Id = @Id;
END;
