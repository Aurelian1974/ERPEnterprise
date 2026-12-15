CREATE OR ALTER PROCEDURE intg.usp_AnafMessage_List
    @CompanyId int,
    @From      datetime2(3) = NULL,
    @To        datetime2(3) = NULL,
    @Kind      char(1) = NULL,
    @Status    tinyint = NULL,
    @Id        bigint = NULL
AS
BEGIN
    -- Mesajele SPV ale firmei (ecranul i2-01): perioada dupa momentul ANAF, sensul (tipul) si starea; cel mult 500, cele mai noi intai. Cu @Id, un mesaj.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) m.Id, m.AnafId, m.Kind, m.UploadIndex, m.IssuerCif, m.BuyerCif, m.CreatedAtAnaf, m.Details, m.DownloadedAt, m.ZipAttachmentId,
           m.HandedOverAt, m.Status, r.RequestId, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId
    FROM intg.AnafMessage AS m
    LEFT JOIN intg.AnafRequest AS r ON r.ResponseMessageId = m.Id
    WHERE m.CompanyId = @CompanyId AND (@Id IS NULL OR m.Id = @Id)
      AND (@From IS NULL OR m.CreatedAtAnaf >= @From) AND (@To IS NULL OR m.CreatedAtAnaf < @To)
      AND (@Kind IS NULL OR m.Kind = @Kind) AND (@Status IS NULL OR m.Status = @Status)
    ORDER BY m.CreatedAtAnaf DESC, m.Id DESC;
END;
