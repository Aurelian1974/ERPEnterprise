CREATE OR ALTER PROCEDURE intg.usp_AnafMessage_SetZip
    @Id              bigint,
    @ZipAttachmentId int,
    @At              datetime2(3)
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- ZIP-ul descarcat al mesajului SPV (02.14, 3.4): „Descarcat”; un mesaj care are deja fisierul il pastreaza. 55201 mesaj inexistent.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE intg.AnafMessage
    SET ZipAttachmentId = ISNULL(ZipAttachmentId, @ZipAttachmentId), DownloadedAt = ISNULL(DownloadedAt, @At), Status = CASE WHEN Status IN (1, 4) THEN 2 ELSE Status END
    WHERE Id = @Id;
    IF @@ROWCOUNT = 0
        THROW 55201, N'Mesajul SPV nu există.', 1;
END;
