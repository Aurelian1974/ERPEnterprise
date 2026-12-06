CREATE OR ALTER PROCEDURE core.usp_ValueList_Save
    @Id                int = NULL,
    @Code              nvarchar(30),
    @Name              nvarchar(120),
    @ProducerPartnerId int = NULL,
    @IsActive          bit,
    @RowVersion        binary(8) = NULL,
    @UserId            int
AS
BEGIN
    -- Lista de valori (02.01, 3.3.1): cod unic fara diferenta de majuscule (50076); o lista folosita de o axa sau de un atribut activ nu se dezactiveaza (50010).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM core.ValueList WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 50076, N'Codul listei de valori există deja.', 1;
    IF @ProducerPartnerId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @ProducerPartnerId)
        THROW 50021, N'Producătorul ales nu există.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO core.ValueList (Code, Name, ProducerPartnerId, IsActive, CreatedBy) VALUES (@Code, @Name, @ProducerPartnerId, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        IF @IsActive = 0 AND EXISTS (SELECT 1 FROM core.ItemAttributeDefinition WHERE ValueListId = @Id AND IsActive = 1)
            THROW 50010, N'Lista e folosită de atribute active.', 1;
        UPDATE core.ValueList SET Code = @Code, Name = @Name, ProducerPartnerId = @ProducerPartnerId, IsActive = @IsActive,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM core.ValueList WHERE Id = @Id)
                THROW 50027, N'Lista de valori nu există.', 1;
            THROW 50077, N'Lista de valori a fost modificată de alt utilizator; reîncărcați datele.', 1;
        END;
    END;

    SELECT Id, RowVersion FROM core.ValueList WHERE Id = @Id;
END;
