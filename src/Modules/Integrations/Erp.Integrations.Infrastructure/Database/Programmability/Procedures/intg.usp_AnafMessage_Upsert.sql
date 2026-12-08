CREATE OR ALTER PROCEDURE intg.usp_AnafMessage_Upsert
    @ConnectionId    int,
    @AnafId          bigint,
    @CompanyId       int,
    @Cif             varchar(13),
    @Kind            char(1),
    @UploadIndex     bigint = NULL,
    @IssuerCif       varchar(13) = NULL,
    @BuyerCif        varchar(13) = NULL,
    @CreatedAtAnaf   datetime2(3),
    @Details         nvarchar(1000) = NULL,
    @ZipAttachmentId int = NULL,
    @DownloadedAt    datetime2(3) = NULL
AS
BEGIN
    -- Mesajul SPV (02.14, 3.4), unic pe conexiune si id: creat la prima vedere, completat cu ZIP-ul la descarcare (Descarcat). Un mesaj deja descarcat
    -- isi pastreaza fisierul. Intoarce Id-ul si ZipAttachmentId-ul pastrat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Kind NOT IN ('T', 'E', 'P', 'R')
        THROW 55108, N'Tipul mesajului SPV este invalid.', 1;

    DECLARE @Id bigint;
    SELECT @Id = Id FROM intg.AnafMessage WITH (UPDLOCK, HOLDLOCK) WHERE ConnectionId = @ConnectionId AND AnafId = @AnafId;
    IF @Id IS NULL
    BEGIN
        INSERT INTO intg.AnafMessage (ConnectionId, AnafId, CompanyId, Cif, Kind, UploadIndex, IssuerCif, BuyerCif, CreatedAtAnaf, Details, DownloadedAt,
                                      ZipAttachmentId, Status)
        VALUES (@ConnectionId, @AnafId, @CompanyId, @Cif, @Kind, @UploadIndex, @IssuerCif, @BuyerCif, @CreatedAtAnaf, LEFT(@Details, 1000), @DownloadedAt,
                @ZipAttachmentId, CASE WHEN @ZipAttachmentId IS NULL THEN 1 ELSE 2 END);
        SET @Id = CAST(SCOPE_IDENTITY() AS bigint);
    END
    ELSE IF @ZipAttachmentId IS NOT NULL
        UPDATE intg.AnafMessage
        SET ZipAttachmentId = ISNULL(ZipAttachmentId, @ZipAttachmentId), DownloadedAt = ISNULL(DownloadedAt, @DownloadedAt),
            UploadIndex = ISNULL(UploadIndex, @UploadIndex), Status = CASE WHEN Status = 1 THEN 2 ELSE Status END
        WHERE Id = @Id;

    SELECT Id, ZipAttachmentId FROM intg.AnafMessage WHERE Id = @Id;
END;
