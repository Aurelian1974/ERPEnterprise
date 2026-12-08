CREATE OR ALTER PROCEDURE intg.usp_AnafConnection_SetTokens
    @Id                    int,
    @AccessTokenProtected  varbinary(max),
    @AccessTokenExpiresAt  datetime2(3),
    @RefreshTokenProtected varbinary(max),
    @RefreshTokenExpiresAt datetime2(3),
    @AuthorizedByName      nvarchar(200) = NULL,
    @AuthorizedAt          datetime2(3) = NULL,
    @Status                tinyint,
    @UserId                int
AS
BEGIN
    -- Token-urile noi, criptate (02.14, 4.1 pasii 3-4): la autorizare cu cine si cand a autorizat (numele din token, altfel utilizatorul ERP), la
    -- reimprospatare (@AuthorizedAt NULL) se pastreaza autorizarea.
    -- Token-urile vechi se inlocuiesc in aceeasi instructiune. O conexiune dezactivata nu primeste token-uri (55004). 55001 conexiune inexistenta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Status NOT IN (2, 3, 4)
        THROW 55008, N'Starea conexiunii după token-uri noi este activă, expiră curând sau expirată.', 1;

    DECLARE @Current tinyint;
    SELECT @Current = c.Status FROM intg.AnafConnection AS c WITH (UPDLOCK, HOLDLOCK) WHERE c.Id = @Id;
    IF @Current IS NULL
        THROW 55001, N'Conexiunea ANAF nu există.', 1;
    IF @Current = 5
        THROW 55004, N'Conexiunea ANAF este dezactivată.', 1;

    UPDATE intg.AnafConnection
    SET AccessTokenProtected = @AccessTokenProtected, AccessTokenExpiresAt = @AccessTokenExpiresAt,
        RefreshTokenProtected = @RefreshTokenProtected, RefreshTokenExpiresAt = @RefreshTokenExpiresAt,
        AuthorizedByName = CASE WHEN @AuthorizedAt IS NULL THEN AuthorizedByName
            ELSE COALESCE(@AuthorizedByName, (SELECT u.DisplayName FROM core.[User] AS u WHERE u.Id = @UserId)) END,
        AuthorizedAt = ISNULL(@AuthorizedAt, AuthorizedAt),
        Status = @Status, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
END;
