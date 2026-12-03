CREATE OR ALTER PROCEDURE core.usp_NomenclatureImport_Decide
    @BatchId         int,
    @LineId          int          = NULL,
    @Nomenclature    varchar(2)   = NULL,
    @ChangeKind      tinyint      = NULL,
    @Decision        tinyint,
    @Reason          nvarchar(500) = NULL,
    @ReplacementCode varchar(10)  = NULL,
    @ReviewItems     bit          = 0,
    @UserId          int
AS
BEGIN
    -- Decizia pe o propunere sau pe un grup (02.04 A6 3.7 pasul 3). Inlocuitorul ales trebuie sa fie unul dintre cei propusi.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.NomenclatureImportBatch WHERE Id = @BatchId AND Status = 1)
        THROW 50027, N'Lotul de import nu există sau a fost deja aplicat.', 1;

    IF @ReplacementCode IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM core.NomenclatureImportLine
        WHERE Id = @LineId AND BatchId = @BatchId AND ChangeKind = 2
          AND (',' + Replacements + ',') LIKE '%,' + @ReplacementCode + ',%')
        THROW 50021, N'Înlocuitorul ales nu este printre codurile propuse pentru codul eliminat.', 1;

    UPDATE core.NomenclatureImportLine
    SET Decision = @Decision,
        DecisionReason = CASE WHEN @Decision = 2 THEN @Reason ELSE NULL END,
        ReplacementCode = CASE WHEN @LineId IS NOT NULL AND @ReplacementCode IS NOT NULL THEN @ReplacementCode ELSE ReplacementCode END,
        ReviewItems = CASE WHEN @LineId IS NOT NULL THEN @ReviewItems ELSE ReviewItems END
    WHERE BatchId = @BatchId
      AND (@LineId IS NULL OR Id = @LineId)
      AND (@Nomenclature IS NULL OR Nomenclature = @Nomenclature)
      AND (@ChangeKind IS NULL OR ChangeKind = @ChangeKind);

    SELECT @@ROWCOUNT;
END;
