CREATE OR ALTER PROCEDURE core.usp_Attachment_Copy
    @FromCompanyId  int,
    @EntityType     varchar(60),
    @FromEntityId   bigint,
    @ToCompanyId    int,
    @ToEntityType   varchar(60),
    @ToEntityId     bigint,
    @UserId         int
AS
BEGIN
    -- SP-25, exceptie: firma vine in parametru cu alt nume (operatie intre firme sau pe nomenclator comun cu randuri ale firmei).
    -- Copiaza atasamentele unei entitati a firmei sursa la o entitate a altei firme din aceeasi baza (IAttachmentStore.CopyAsync; de exemplu fisa
    -- transferata in grup, 02.15 M5 3.6). Continutul ramane acelasi (acelasi hash); fisierele au fost verificate la salvarea lor. Intoarce numarul copiat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO core.Attachment (CompanyId, EntityType, EntityId, FileName, ContentType, Size, Sha256, StorageKind, StoragePath, Content, CreatedBy)
    SELECT @ToCompanyId, @ToEntityType, @ToEntityId, a.FileName, a.ContentType, a.Size, a.Sha256, a.StorageKind, a.StoragePath, a.Content, @UserId
    FROM core.Attachment AS a
    WHERE a.EntityType = @EntityType AND a.EntityId = @FromEntityId AND a.CompanyId = @FromCompanyId
    ORDER BY a.Id;

    SELECT @@ROWCOUNT AS Copied;
END;
