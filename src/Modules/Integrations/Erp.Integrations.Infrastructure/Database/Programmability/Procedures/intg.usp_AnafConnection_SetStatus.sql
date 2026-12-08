CREATE OR ALTER PROCEDURE intg.usp_AnafConnection_SetStatus
    @Id     int,
    @Status tinyint,
    @UserId int
AS
BEGIN
    -- Starea conexiunii (02.14, 3.1): 3 expira curand, 4 expirata (jobul de reimprospatare), 5 dezactivata. Reactivarea (2) e permisa doar pentru o conexiune
    -- dezactivata si duce la „Activa” daca are token-uri, altfel la „Neautorizata”. 55001 conexiune inexistenta, 55008 stare nepermisa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current tinyint, @HasTokens bit;
    SELECT @Current = c.Status, @HasTokens = CASE WHEN c.RefreshTokenProtected IS NULL THEN 0 ELSE 1 END
    FROM intg.AnafConnection AS c WITH (UPDLOCK, HOLDLOCK) WHERE c.Id = @Id;
    IF @Current IS NULL
        THROW 55001, N'Conexiunea ANAF nu există.', 1;
    IF @Status NOT IN (2, 3, 4, 5) OR (@Status = 2 AND @Current <> 5) OR (@Status IN (3, 4) AND @Current = 5)
        THROW 55008, N'Starea cerută nu este permisă pentru conexiunea ANAF.', 1;

    UPDATE intg.AnafConnection
    SET Status = CASE WHEN @Status = 2 AND @HasTokens = 0 THEN 1 ELSE @Status END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND Status <> @Status;
END;
