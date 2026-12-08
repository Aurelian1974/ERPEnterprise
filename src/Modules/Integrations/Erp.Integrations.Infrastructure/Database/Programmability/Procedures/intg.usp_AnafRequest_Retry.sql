CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_Retry
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- „Reincearca” (ecranul i2-01): o cerere cu eroare de transmitere devine scadenta acum (NextAttemptAt NULL); o stare finala nu se reia (documentul se retrimite din modulul
    -- lui, ca cerere noua). 55102 cerere inexistenta in firma, 55103 cerere in alta stare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint;
    SELECT @Status = Status FROM intg.AnafRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 55102, N'Cererea către ANAF nu există.', 1;
    IF @Status <> 5
        THROW 55103, N'Doar o cerere cu eroare de transmitere se reîncearcă; documentul se retrimite din modulul lui.', 1;

    UPDATE intg.AnafRequest SET NextAttemptAt = NULL, ModifiedAt = sysutcdatetime() WHERE Id = @Id;
END;
