CREATE OR ALTER PROCEDURE core.usp_IdempotencyKey_Claim
    @UserId      int,
    @Key         nvarchar(100),
    @RequestType nvarchar(300)
AS
BEGIN
    -- 4.1: rezerva cheia de idempotenta in tranzactia comenzii. UPDLOCK + HOLDLOCK serializeaza cererile cu aceeasi cheie:
    -- a doua asteapta commit-ul primei si primeste randul existent (fara eroare de unicitate, fara document dublu).
    -- Daca randul exista, se intoarce (RequestType, ResultJson); altfel se insereaza si nu se intoarce nimic.
    -- Cheia e valabila durata din setarea Retention.Policy ($.idempotencyHours, 24-720, implicit 24; 4.9): una mai veche e tratata ca noua
    -- (randul e reluat de cererea curenta), chiar daca jobul de retentie nu a sters-o inca.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Hours int = (
        SELECT TRY_CAST(JSON_VALUE(Value, '$.idempotencyHours') AS int)
        FROM core.Setting
        WHERE Scope = 'Installation' AND ScopeId IS NULL AND [Key] = 'Retention.Policy' AND ISJSON(Value) = 1);
    IF @Hours IS NULL OR @Hours NOT BETWEEN 24 AND 720
        SET @Hours = 24;

    DECLARE @Id bigint, @CreatedAt datetime2(3);
    SELECT @Id = Id, @CreatedAt = CreatedAt
    FROM core.IdempotencyKey WITH (UPDLOCK, HOLDLOCK)
    WHERE UserId = @UserId AND [Key] = @Key;

    IF @Id IS NOT NULL AND @CreatedAt >= DATEADD(hour, -@Hours, SYSUTCDATETIME())
    BEGIN
        SELECT RequestType, ResultJson
        FROM core.IdempotencyKey
        WHERE Id = @Id;
        RETURN;
    END;

    IF @Id IS NOT NULL
    BEGIN
        UPDATE core.IdempotencyKey
        SET RequestType = @RequestType, ResultJson = NULL, CreatedAt = SYSUTCDATETIME()
        WHERE Id = @Id;
        RETURN;
    END;

    INSERT INTO core.IdempotencyKey (UserId, [Key], RequestType)
    VALUES (@UserId, @Key, @RequestType);
END;
