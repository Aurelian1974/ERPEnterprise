CREATE OR ALTER PROCEDURE core.usp_PaymentMethod_Save
    @Id                       int = NULL,
    @Code                     nvarchar(20),
    @Name                     nvarchar(100),
    @PaymentMeansCode         varchar(3),
    @Kind                     tinyint,
    @RequiresImmediatePayment bit,
    @IsActive                 bit,
    @SortOrder                int,
    @RowVersion               binary(8) = NULL,
    @UserId                   int
AS
BEGIN
    -- Modalitatea de plata (02.03, V1 3.8; Nucleu 3.5): cod unic fara diferenta de majuscule (SQL-24), codul UNCL 4461 activ. Nimic nu se sterge (SQL-20):
    -- o modalitate folosita se dezactiveaza. Codul unei modalitati livrate nu se schimba (il cauta seed-ul si setarile firmelor).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.PaymentMeansCode WHERE Code = @PaymentMeansCode AND IsActive = 1)
        THROW 50021, N'Codul UNCL 4461 al modalității de plată nu există.', 1;

    IF EXISTS (SELECT 1 FROM core.PaymentMethod WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 50018, N'Codul modalității de plată există deja.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO core.PaymentMethod (Code, Name, PaymentMeansCode, Kind, RequiresImmediatePayment, IsActive, SortOrder, CreatedBy)
        VALUES (@Code, @Name, @PaymentMeansCode, @Kind, @RequiresImmediatePayment, @IsActive, @SortOrder, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        IF EXISTS (SELECT 1 FROM core.PaymentMethod WHERE Id = @Id AND IsSystem = 1 AND CodeKey <> UPPER(@Code))
            THROW 50021, N'Codul unei modalități de plată livrate nu se schimbă.', 1;

        UPDATE core.PaymentMethod
        SET Code = @Code, Name = @Name, PaymentMeansCode = @PaymentMeansCode, Kind = @Kind, RequiresImmediatePayment = @RequiresImmediatePayment,
            IsActive = @IsActive, SortOrder = @SortOrder, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM core.PaymentMethod WHERE Id = @Id)
                THROW 50027, N'Modalitatea de plată nu există.', 1;
            THROW 50006, N'Modalitatea de plată a fost modificată de alt utilizator; reîncărcați datele.', 1;
        END;
    END;

    SELECT Id, RowVersion FROM core.PaymentMethod WHERE Id = @Id;
END;
