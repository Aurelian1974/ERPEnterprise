CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_SetFailed
    @Id             bigint,
    @Error          nvarchar(2000),
    @OutcomeUnknown bit,
    @NextAttemptAt  datetime2(3),
    @MaxAttempts    int
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- O incarcare esuata (02.14, 4.3 pasul 5): „Eroare de transmitere”, incercarea numarata, reluare la @NextAttemptAt; la @MaxAttempts, „Abandonata”.
    -- @OutcomeUnknown = 1: corpul poate fi ajuns la ANAF (timeout, 5xx), deci la reluare se cauta intai mesajul in lista. Intoarce starea, incercarile si
    -- Publish = 1 cand trebuie publicat EFacturaEroareTransmitere (prima eroare a cererii si abandonul). 55102 inexistenta, 55103 cerere in alta stare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current tinyint, @Attempts int, @Published bit;
    SELECT @Current = Status, @Attempts = Attempts + 1, @Published = ErrorPublished FROM intg.AnafRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id;
    IF @Current IS NULL
        THROW 55102, N'Cererea către ANAF nu există.', 1;
    IF @Current NOT IN (1, 5)
        THROW 55103, N'Cererea către ANAF nu mai poate fi încărcată.', 1;

    DECLARE @Status tinyint = CASE WHEN @Attempts >= @MaxAttempts THEN 6 ELSE 5 END;
    UPDATE intg.AnafRequest
    SET Status = @Status, Attempts = @Attempts, LastError = LEFT(@Error, 2000), UploadOutcomeUnknown = CASE WHEN @OutcomeUnknown = 1 THEN 1 ELSE UploadOutcomeUnknown END,
        ErrorPublished = 1, NextAttemptAt = CASE WHEN @Status = 6 THEN NULL ELSE @NextAttemptAt END, ModifiedAt = sysutcdatetime()
    WHERE Id = @Id;

    SELECT @Status AS Status, @Attempts AS Attempts, CAST(CASE WHEN @Published = 0 OR @Status = 6 THEN 1 ELSE 0 END AS bit) AS Publish;
END;
