CREATE OR ALTER PROCEDURE fa.usp_ItemAssetProfile_Save
    @CompanyId         int,
    @UserId            int,
    @ItemId            int,
    @AssetGroupId      int = NULL,
    @ClassificationId  int = NULL
AS
BEGIN
    -- Profilul de imobilizare al unui articol (02.15 M2.4b): grupa activa a firmei (nu de obiecte de inventar) si, optional, o clasa selectabila; grupa goala sterge profilul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Item WHERE Id = @ItemId)
        THROW 65015, N'Articolul nu există.', 1;

    IF @AssetGroupId IS NULL
    BEGIN
        DELETE FROM fa.ItemAssetProfile WHERE CompanyId = @CompanyId AND ItemId = @ItemId;
        RETURN;
    END;

    IF NOT EXISTS (SELECT 1 FROM fa.AssetGroup WHERE Id = @AssetGroupId AND CompanyId = @CompanyId AND IsActive = 1 AND Nature <> 5)
        THROW 65119, N'Grupa aleasă nu există în firmă, e inactivă sau e de obiecte de inventar.', 1;
    IF @ClassificationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.AssetClassification WHERE Id = @ClassificationId AND IsSelectable = 1)
        THROW 65002, N'Clasa aleasă nu se poate folosi pe fișe (alegeți o clasă de ultim nivel, în vigoare).', 1;

    UPDATE fa.ItemAssetProfile
    SET AssetGroupId = @AssetGroupId, ClassificationId = @ClassificationId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND ItemId = @ItemId;

    IF @@ROWCOUNT = 0
        INSERT INTO fa.ItemAssetProfile (CompanyId, ItemId, AssetGroupId, ClassificationId, CreatedBy)
        VALUES (@CompanyId, @ItemId, @AssetGroupId, @ClassificationId, @UserId);
END;
