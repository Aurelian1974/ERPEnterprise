CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_Get
    @Id bigint
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- O cerere (02.14, 3.3), pentru publicarea evenimentelor de raspuns.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.RequestId, r.CompanyId, r.Kind, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceAttempt, r.Status, r.UploadIndex,
           r.DownloadId, r.Attempts, r.LastError, r.CreatedBy
    FROM intg.AnafRequest AS r
    WHERE r.Id = @Id;
END;
