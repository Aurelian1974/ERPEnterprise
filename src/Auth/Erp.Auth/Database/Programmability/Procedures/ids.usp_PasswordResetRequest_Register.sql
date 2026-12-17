CREATE OR ALTER PROCEDURE ids.usp_PasswordResetRequest_Register
    @UserAccountId int,
    @MaxPerHour    int
AS
BEGIN
    -- O cerere de recuperare a parolei prin e-mail (02.01, 11.2; R14), in tranzactia apelantului: intoarce 1 daca intra in limita pe ora a contului,
    -- altfel 0, fara sa scrie nimic. Contul se blocheaza, ca doua cereri simultane sa nu treaca amandoua peste limita.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now datetime2(3) = SYSUTCDATETIME();
    DECLARE @Id int = (SELECT Id FROM ids.UserAccount WITH (UPDLOCK, ROWLOCK) WHERE Id = @UserAccountId);
    IF @Id IS NULL
        THROW 64004, N'Contul de autentificare nu există.', 1;

    IF (SELECT COUNT(*) FROM ids.PasswordResetRequest WHERE UserAccountId = @Id AND RequestedAt > DATEADD(HOUR, -1, @Now)) >= @MaxPerHour
    BEGIN
        SELECT CAST(0 AS bit) AS Accepted;
        RETURN;
    END;

    DELETE FROM ids.PasswordResetRequest WHERE UserAccountId = @Id AND RequestedAt < DATEADD(DAY, -1, @Now);
    INSERT INTO ids.PasswordResetRequest (UserAccountId, RequestedAt) VALUES (@Id, @Now);
    SELECT CAST(1 AS bit) AS Accepted;
END;
