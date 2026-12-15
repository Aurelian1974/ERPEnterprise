CREATE OR ALTER PROCEDURE sales.usp_PriceRoundingRule_Save
    @Id         int = NULL,
    @Code       nvarchar(20),
    @Name       nvarchar(100),
    @Step       decimal(19,6),
    @Ending     decimal(19,6) = NULL,
    @Direction  tinyint,
    @IsActive   bit,
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- SP-25, exceptie: nomenclator al instalarii, comun firmelor; tabelele pe firma sunt citite numai pentru legaturi sau folosire in orice firma.
    -- O regula de rotunjire (02.03, V2 3.2). Pasul pozitiv, terminatia mai mica decat pasul si doar in sus sau in jos (52019); cod duplicat (52021);
    -- codul unei reguli folosite nu se schimba, iar pasul, terminatia si sensul ei nici atat: preturile calculate deja ar avea alta regula (52014);
    -- regula lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF ISNULL(@Step, 0) <= 0 OR ISNULL(@Direction, 0) NOT BETWEEN 1 AND 3 OR (@Ending IS NOT NULL AND (@Ending < 0 OR @Ending >= @Step OR @Direction = 1))
        THROW 52019, N'Regula de rotunjire nu e validă: pasul e pozitiv, iar terminația e mai mică decât pasul și cere sensul în sus sau în jos.', 1;

    BEGIN TRANSACTION;

    IF EXISTS (SELECT 1 FROM sales.PriceRoundingRule WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 52021, N'Există deja o regulă de rotunjire cu acest cod.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.PriceRoundingRule (Code, Name, Step, Ending, Direction, IsActive, CreatedBy)
        VALUES (@Code, @Name, @Step, @Ending, @Direction, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Old TABLE (Code nvarchar(20), Step decimal(19,6), Ending decimal(19,6) NULL, Direction tinyint);
        INSERT INTO @Old SELECT Code, Step, Ending, Direction FROM sales.PriceRoundingRule WITH (UPDLOCK) WHERE Id = @Id;
        IF NOT EXISTS (SELECT 1 FROM @Old)
            THROW 52020, N'Regula de rotunjire nu există.', 1;

        IF (EXISTS (SELECT 1 FROM sales.PriceList WHERE RoundingRuleId = @Id) OR EXISTS (SELECT 1 FROM sales.PriceChange WHERE RoundingRuleId = @Id))
           AND EXISTS (SELECT 1 FROM @Old WHERE UPPER(Code) <> UPPER(@Code) OR Step <> @Step OR Direction <> @Direction
                                             OR ISNULL(Ending, -1) <> ISNULL(@Ending, -1))
            THROW 52014, N'Regula este folosită; codul, pasul, terminația și sensul ei nu se mai schimbă.', 1;

        UPDATE sales.PriceRoundingRule
        SET Code = @Code, Name = @Name, Step = @Step, Ending = @Ending, Direction = @Direction, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 52017, N'Regula de rotunjire a fost modificată de alt utilizator; reîncărcați datele.', 1;
    END;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM sales.PriceRoundingRule WHERE Id = @Id;
END;
