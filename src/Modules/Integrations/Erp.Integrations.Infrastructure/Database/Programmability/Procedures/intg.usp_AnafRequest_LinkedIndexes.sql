CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_LinkedIndexes
    @Indexes varchar(max)
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Dintre indexii de incarcare dati (lista separata prin virgula), cei deja legati de o cerere (02.14, 4.3, cazul limita 1).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.UploadIndex
    FROM intg.AnafRequest AS r
    WHERE r.UploadIndex IN (SELECT TRY_CAST(s.value AS bigint) FROM STRING_SPLIT(@Indexes, ',') AS s WHERE TRY_CAST(s.value AS bigint) IS NOT NULL);
END;
