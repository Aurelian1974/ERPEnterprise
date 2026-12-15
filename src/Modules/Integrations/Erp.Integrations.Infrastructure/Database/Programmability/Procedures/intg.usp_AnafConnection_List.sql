CREATE OR ALTER PROCEDURE intg.usp_AnafConnection_List
    @Id int = NULL
AS
BEGIN
    -- SP-25, exceptie: conexiunile ANAF sunt ale instalarii; firmele legate se numara, nu se intorc.
    -- Conexiunile ANAF (02.14, 3.1) fara secrete (regula 2): doar daca exista secretul si token-urile, cu expirarile si firmele deservite.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Name, c.Environment, c.ClientId, c.RedirectUri, c.Status,
        CAST(CASE WHEN c.RefreshTokenProtected IS NULL THEN 0 ELSE 1 END AS bit) AS IsAuthorized,
        c.AccessTokenExpiresAt, c.RefreshTokenExpiresAt, c.AuthorizedByName, c.AuthorizedAt,
        (SELECT COUNT(*) FROM intg.AnafCompany AS ac WHERE ac.ConnectionId = c.Id) AS CompanyCount,
        c.RowVersion
    FROM intg.AnafConnection AS c
    WHERE @Id IS NULL OR c.Id = @Id
    ORDER BY c.Name;
END;
