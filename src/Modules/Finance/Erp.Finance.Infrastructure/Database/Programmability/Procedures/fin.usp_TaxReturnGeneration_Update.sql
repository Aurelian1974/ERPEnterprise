CREATE OR ALTER PROCEDURE fin.usp_TaxReturnGeneration_Update
    @Id        int,
    @Status    tinyint,
    @Progress  tinyint,
    @Stage     nvarchar(200) = NULL,
    @Segments  int = NULL,
    @Error     nvarchar(1000) = NULL
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Starea unei cereri de generare (C4.5b): preluarea (1 -> 2, intoarce 1 doar pentru jobul care a preluat-o), progresul, sfarsitul (3 gata,
    -- 4 esuata, cu eroarea). Scrierile sunt scurte si confirmate imediat, ca progresul sa se vada in timpul generarii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE fin.TaxReturnGeneration
    SET Status = @Status, Progress = @Progress, Stage = ISNULL(@Stage, Stage), Segments = ISNULL(@Segments, Segments), Error = @Error,
        StartedAt = CASE WHEN @Status = 2 AND Status = 1 THEN SYSUTCDATETIME() ELSE StartedAt END,
        FinishedAt = CASE WHEN @Status IN (3, 4) THEN SYSUTCDATETIME() ELSE NULL END
    WHERE Id = @Id AND (Status = @Status OR (Status = 1 AND @Status = 2) OR (Status = 2 AND @Status IN (3, 4)));
    SELECT @@ROWCOUNT AS Updated;
END;
