CREATE OR ALTER PROCEDURE fa.usp_AssetCount_ScanPhoto
    @CompanyId     int,
    @AssetCountId  bigint,
    @UserId        int,
    @ScanId        uniqueidentifier,
    @AttachmentId  int
AS
BEGIN
    -- Poza unei scanari (02.15 M7 3.2; pasul M7.2), atasata de cel care a scanat cat inventarul e in desfasurare; o poza noua o inlocuieste
    -- pe cea veche (atasamentul vechi ramane in istoric). 65852 inventarul nu e in desfasurare; 65015 scanarea nu exista sau nu e a utilizatorului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT Status FROM fa.AssetCount WHERE Id = @AssetCountId AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există.', 1;
    IF @Status <> 2
        THROW 65852, N'Inventarul nu este în desfășurare: scanările nu se mai primesc.', 1;

    UPDATE fa.AssetCountScan SET PhotoAttachmentId = @AttachmentId
    WHERE ScanId = @ScanId AND AssetCountId = @AssetCountId AND ScannedBy = @UserId;
    IF @@ROWCOUNT = 0
        THROW 65015, N'Scanarea nu există.', 1;
END;
