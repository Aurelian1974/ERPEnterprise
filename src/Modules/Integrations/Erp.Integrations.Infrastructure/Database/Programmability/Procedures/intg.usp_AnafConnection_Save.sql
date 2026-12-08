CREATE OR ALTER PROCEDURE intg.usp_AnafConnection_Save
    @Id                    int = NULL,
    @Name                  nvarchar(100),
    @Environment           tinyint,
    @ClientId              nvarchar(200),
    @ClientSecretProtected varbinary(max) = NULL,
    @RedirectUri           nvarchar(400),
    @RowVersion            binary(8) = NULL,
    @UserId                int
AS
BEGIN
    -- Creeaza sau modifica conexiunea ANAF (02.14, 3.1, 4.1 pasul 1). Secretul vine criptat; NULL la modificare = pastreaza secretul existent.
    -- Alt client, alt secret sau alt mediu anuleaza autorizarea: token-urile se sterg si conexiunea revine „Neautorizata” (o conexiune dezactivata ramane asa).
    -- 55001 conexiune inexistenta, 55005 nume folosit, 55006 versiune diferita, 55008 date incomplete. Intoarce Id-ul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Environment NOT IN (1, 2) OR LEN(LTRIM(RTRIM(@Name))) = 0 OR LEN(LTRIM(RTRIM(@ClientId))) = 0 OR LEN(LTRIM(RTRIM(@RedirectUri))) = 0
        THROW 55008, N'Conexiunea ANAF cere numele, mediul, client id-ul și adresa de callback.', 1;
    IF EXISTS (SELECT 1 FROM intg.AnafConnection AS c WHERE c.Name = @Name AND (@Id IS NULL OR c.Id <> @Id))
        THROW 55005, N'Există deja o conexiune ANAF cu acest nume.', 1;

    IF @Id IS NULL
    BEGIN
        IF @ClientSecretProtected IS NULL
            THROW 55008, N'Secretul clientului este obligatoriu la crearea conexiunii.', 1;
        INSERT INTO intg.AnafConnection (Name, Environment, ClientId, ClientSecretProtected, RedirectUri, Status, CreatedBy)
        VALUES (@Name, @Environment, @ClientId, @ClientSecretProtected, @RedirectUri, 1, @UserId);
        SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;
        RETURN;
    END;

    DECLARE @Current binary(8), @OldEnvironment tinyint, @OldClientId nvarchar(200), @OldRedirect nvarchar(400), @Status tinyint;
    SELECT @Current = c.RowVersion, @OldEnvironment = c.Environment, @OldClientId = c.ClientId, @OldRedirect = c.RedirectUri, @Status = c.Status
    FROM intg.AnafConnection AS c WITH (UPDLOCK, HOLDLOCK)
    WHERE c.Id = @Id;
    IF @Current IS NULL
        THROW 55001, N'Conexiunea ANAF nu există.', 1;
    IF @RowVersion IS NULL OR @RowVersion <> @Current
        THROW 55006, N'Conexiunea ANAF a fost modificată între timp; reîncărcați fișa.', 1;

    DECLARE @Reset bit = CASE WHEN @ClientSecretProtected IS NOT NULL OR @Environment <> @OldEnvironment OR @ClientId <> @OldClientId
        OR @RedirectUri <> @OldRedirect THEN 1 ELSE 0 END;

    UPDATE intg.AnafConnection
    SET Name = @Name, Environment = @Environment, ClientId = @ClientId, ClientSecretProtected = ISNULL(@ClientSecretProtected, ClientSecretProtected),
        RedirectUri = @RedirectUri,
        AccessTokenProtected = CASE WHEN @Reset = 1 THEN NULL ELSE AccessTokenProtected END,
        AccessTokenExpiresAt = CASE WHEN @Reset = 1 THEN NULL ELSE AccessTokenExpiresAt END,
        RefreshTokenProtected = CASE WHEN @Reset = 1 THEN NULL ELSE RefreshTokenProtected END,
        RefreshTokenExpiresAt = CASE WHEN @Reset = 1 THEN NULL ELSE RefreshTokenExpiresAt END,
        AuthorizedByName = CASE WHEN @Reset = 1 THEN NULL ELSE AuthorizedByName END,
        AuthorizedAt = CASE WHEN @Reset = 1 THEN NULL ELSE AuthorizedAt END,
        Status = CASE WHEN @Reset = 1 AND @Status <> 5 THEN 1 ELSE Status END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    SELECT @Id AS Id;
END;
