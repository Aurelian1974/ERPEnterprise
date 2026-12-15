CREATE OR ALTER PROCEDURE intg.usp_AnafConnection_Credentials
    @Id int
AS
BEGIN
    -- Datele de autentificare ale conexiunii (02.14, 4.1), criptate: doar pentru clientul OAuth din Infrastructure, niciodata prin API (regula 2).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Environment, c.ClientId, c.ClientSecretProtected, c.RedirectUri, c.AccessTokenProtected, c.AccessTokenExpiresAt,
        c.RefreshTokenProtected, c.RefreshTokenExpiresAt, c.Status
    FROM intg.AnafConnection AS c
    WHERE c.Id = @Id;
END;
