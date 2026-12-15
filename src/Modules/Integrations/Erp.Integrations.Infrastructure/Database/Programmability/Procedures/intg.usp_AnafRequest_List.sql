CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_List
    @CompanyId int,
    @From      datetime2(3) = NULL,
    @To        datetime2(3) = NULL,
    @Status    tinyint = NULL
AS
BEGIN
    -- Cererile catre ANAF ale firmei (ecranul i2-01): perioada dupa crearea cererii si starea; cel mult 500, cele mai noi intai, cu mesajul raspunsului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) r.Id, r.RequestId, r.Kind, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceAttempt, r.Status, r.UploadIndex,
           r.DownloadId, r.Attempts, r.NextAttemptAt, r.LastError, r.CreatedAt, r.ResponseMessageId, m.ZipAttachmentId AS ResponseZipAttachmentId
    FROM intg.AnafRequest AS r
    LEFT JOIN intg.AnafMessage AS m ON m.Id = r.ResponseMessageId
    WHERE r.CompanyId = @CompanyId AND (@From IS NULL OR r.CreatedAt >= @From) AND (@To IS NULL OR r.CreatedAt < @To) AND (@Status IS NULL OR r.Status = @Status)
    ORDER BY r.CreatedAt DESC, r.Id DESC;
END;
