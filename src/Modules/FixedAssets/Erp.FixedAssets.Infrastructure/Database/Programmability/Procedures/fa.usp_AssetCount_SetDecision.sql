CREATE OR ALTER PROCEDURE fa.usp_AssetCount_SetDecision
    @CompanyId     int,
    @UserId        int,
    @Id            bigint,
    @AttachmentId  int
AS
BEGIN
    -- Decizia de inventariere semnata (02.15 M7 3.1; pasul 5.1): atasamentul inventarului devine decizia lui (o decizie noua o inlocuieste, cea veche
    -- ramane in atasamente, ca istoric). Se poate atasa cat timp inventarul nu e inchis sau anulat (65405). 65015 inventarul nu exista in firma,
    -- 65406 atasamentul nu e al inventarului. Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT Status FROM fa.AssetCount WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există în firma curentă.', 1;
    IF @Status IN (4, 9)
        THROW 65405, N'Inventarul închis sau anulat nu se mai modifică.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.Attachment WHERE Id = @AttachmentId AND CompanyId = @CompanyId AND EntityType = 'FixedAssets.AssetCount' AND EntityId = @Id)
        THROW 65406, N'Atașamentul nu aparține inventarului.', 1;

    UPDATE fa.AssetCount
    SET DecisionAttachmentId = @AttachmentId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT RowVersion FROM fa.AssetCount WHERE Id = @Id;
END;
