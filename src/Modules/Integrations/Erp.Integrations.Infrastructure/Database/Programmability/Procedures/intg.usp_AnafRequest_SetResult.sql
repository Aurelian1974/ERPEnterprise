CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_SetResult
    @Id                bigint,
    @Status            tinyint,
    @DownloadId        bigint = NULL,
    @ResponseMessageId bigint = NULL,
    @Error             nvarchar(2000) = NULL
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Rezultatul final (02.14, 3.3): 3 Prelucrata OK sau 4 Respinsa (stareMesaj nok sau XML nepreluat la incarcare), cu mesajul SPV al raspunsului. O stare
    -- finala nu se mai schimba; acelasi rezultat din nou nu schimba nimic. Intoarce Changed = 1 la trecere (atunci se publica evenimentul). 55102 inexistenta,
    -- 55108 stare invalida.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Status NOT IN (3, 4)
        THROW 55108, N'Rezultatul cererii ANAF este invalid.', 1;

    DECLARE @Current tinyint;
    SELECT @Current = Status FROM intg.AnafRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id;
    IF @Current IS NULL
        THROW 55102, N'Cererea către ANAF nu există.', 1;
    IF @Current IN (3, 4, 6)
    BEGIN
        SELECT CAST(0 AS bit) AS Changed;
        RETURN;
    END;

    UPDATE intg.AnafRequest
    SET Status = @Status, DownloadId = ISNULL(@DownloadId, DownloadId), ResponseMessageId = ISNULL(@ResponseMessageId, ResponseMessageId),
        LastError = LEFT(@Error, 2000), UploadOutcomeUnknown = 0, NextAttemptAt = NULL, ModifiedAt = sysutcdatetime()
    WHERE Id = @Id;

    SELECT CAST(1 AS bit) AS Changed;
END;
