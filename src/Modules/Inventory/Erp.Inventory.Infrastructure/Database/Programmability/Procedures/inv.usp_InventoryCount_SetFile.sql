CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_SetFile
    @CompanyId    int,
    @Id           bigint,
    @Kind         tinyint,      -- 1 decizia de inventariere, 2 procesul-verbal semnat
    @AttachmentId int,
    @UserId       int
AS
BEGIN
    -- Leaga un atasament al Nucleului de inventar (02.05, S6 3.1, 3.9): decizia sau procesul-verbal semnat. Inventarul finalizat sau anulat: 54653.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT Status FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 54018, N'Inventarul nu există în firma curentă.', 1;
    IF @Status IN (5, 6)
        THROW 54653, N'Inventarul finalizat sau anulat nu mai primește documente.', 1;
    IF @Kind NOT IN (1, 2) OR NOT EXISTS (SELECT 1 FROM core.Attachment WHERE Id = @AttachmentId AND (CompanyId IS NULL OR CompanyId = @CompanyId))
        THROW 54018, N'Atașamentul nu există.', 1;

    UPDATE inv.InventoryCount
    SET DecisionFileId = CASE WHEN @Kind = 1 THEN @AttachmentId ELSE DecisionFileId END,
        MinutesFileId = CASE WHEN @Kind = 2 THEN @AttachmentId ELSE MinutesFileId END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT Id, Number, RowVersion FROM inv.InventoryCount WHERE Id = @Id;
END;
