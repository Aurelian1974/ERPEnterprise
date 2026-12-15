CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_SetUploaded
    @Id            bigint,
    @UploadIndex   bigint,
    @NextAttemptAt datetime2(3)
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Incarcarea reusita (02.14, 4.3 pasul 3) sau legata dupa un timeout (cazul limita 1): „Incarcata” cu indexul, starea se cere de la @NextAttemptAt.
    -- Idempotent pe acelasi index. Intoarce Changed = 1 daca cererea abia a trecut in „Incarcata” (atunci se publica EFacturaTrimisa). 55102 inexistenta,
    -- 55103 cerere in stare finala sau cu alt index.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current bigint;
    SELECT @Status = Status, @Current = UploadIndex FROM intg.AnafRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id;
    IF @Status IS NULL
        THROW 55102, N'Cererea către ANAF nu există.', 1;
    IF @Current = @UploadIndex
    BEGIN
        SELECT CAST(0 AS bit) AS Changed;
        RETURN;
    END;
    IF @Status NOT IN (1, 5) OR @Current IS NOT NULL
        THROW 55103, N'Cererea către ANAF nu mai poate fi încărcată.', 1;

    UPDATE intg.AnafRequest
    SET Status = 2, UploadIndex = @UploadIndex, UploadOutcomeUnknown = 0, LastError = NULL, NextAttemptAt = @NextAttemptAt, ModifiedAt = sysutcdatetime()
    WHERE Id = @Id;

    SELECT CAST(1 AS bit) AS Changed;
END;
