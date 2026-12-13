CREATE OR ALTER PROCEDURE fa.usp_Asset_AssignInventoryNumbers
    @CompanyId int,
    @UserId    int,
    @AssetIds  core.BigIdList READONLY
AS
BEGIN
    -- Alocarea numerelor de inventar (02.15 M1 3.8), in tranzactia validarii (SP-03): fisele fara numar din @AssetIds primesc, in ordinea Id-ului,
    -- numere consecutive din seria grupei (daca e activa) sau din seria implicita a firmei. Seria se blocheaza prin UPDATE, in ordinea Id-ului seriei
    -- (doua validari simultane primesc numere diferite si consecutive, M1-A10). Componentele primesc numarul parintelui cu sufixul /n (ComponentNo).
    -- Numerele alocate nu se refolosesc: fisa stornata isi pastreaza numarul (starea 9). Intoarce fisele cu numerele alocate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 65114, N'Numerele de inventar se alocă doar în tranzacția validării documentului.', 1;

    IF EXISTS (SELECT 1 FROM @AssetIds AS i WHERE NOT EXISTS (SELECT 1 FROM fa.Asset AS a WHERE a.Id = i.Id AND a.CompanyId = @CompanyId))
        THROW 65015, N'Fișa nu există în firma curentă.', 1;

    DECLARE @Pending TABLE (
        AssetId       bigint   NOT NULL PRIMARY KEY,
        SeriesId      int      NULL,
        ParentAssetId bigint   NULL,
        ComponentNo   smallint NULL,
        Seq           bigint   NULL,
        Number        nvarchar(30) NULL
    );

    INSERT INTO @Pending (AssetId, SeriesId, ParentAssetId, ComponentNo)
    SELECT a.Id, CASE WHEN a.ParentAssetId IS NULL THEN COALESCE(gs.Id, ds.Id) END, a.ParentAssetId, a.ComponentNo
    FROM fa.Asset AS a WITH (UPDLOCK)
    JOIN @AssetIds AS i ON i.Id = a.Id
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN fa.InventoryNumberSeries AS gs ON gs.Id = g.InventoryNumberSeriesId AND gs.CompanyId = @CompanyId AND gs.Kind = 1 AND gs.IsActive = 1
    OUTER APPLY (SELECT s.Id FROM fa.InventoryNumberSeries AS s
                 WHERE s.CompanyId = @CompanyId AND s.Kind = 1 AND s.IsDefault = 1 AND s.IsActive = 1) AS ds
    WHERE a.InventoryNumber IS NULL;

    IF EXISTS (SELECT 1 FROM @Pending WHERE ParentAssetId IS NULL AND SeriesId IS NULL)
        THROW 65112, N'Firma nu are o serie activă de numere de inventar (implicită sau a grupei).', 1;

    -- O serie odata: blocarea randului seriei si rezervarea intervalului intr-un singur UPDATE.
    DECLARE @SeriesId int = (SELECT MIN(SeriesId) FROM @Pending), @Count bigint, @First bigint;
    DECLARE @Reserved TABLE (FirstNumber bigint NOT NULL);
    WHILE @SeriesId IS NOT NULL
    BEGIN
        SET @Count = (SELECT COUNT(*) FROM @Pending WHERE SeriesId = @SeriesId);
        DELETE FROM @Reserved;
        UPDATE fa.InventoryNumberSeries
        SET NextNumber = NextNumber + @Count, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        OUTPUT deleted.NextNumber INTO @Reserved (FirstNumber)
        WHERE Id = @SeriesId;
        SET @First = (SELECT FirstNumber FROM @Reserved);

        WITH Ordered AS (
            SELECT p.Seq, ROW_NUMBER() OVER (ORDER BY p.AssetId) AS Rn
            FROM @Pending AS p
            WHERE p.SeriesId = @SeriesId)
        UPDATE Ordered SET Seq = @First + Rn - 1;

        SET @SeriesId = (SELECT MIN(SeriesId) FROM @Pending WHERE SeriesId > @SeriesId);
    END;

    UPDATE p
    SET Number = CONCAT(s.Prefix, N' ', CASE WHEN LEN(CAST(p.Seq AS varchar(20))) >= s.Padding THEN CAST(p.Seq AS varchar(20))
                                             ELSE RIGHT(REPLICATE('0', s.Padding) + CAST(p.Seq AS varchar(20)), s.Padding) END)
    FROM @Pending AS p
    JOIN fa.InventoryNumberSeries AS s ON s.Id = p.SeriesId;

    UPDATE a
    SET InventoryNumber = p.Number, InventoryNumberAllocatedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN @Pending AS p ON p.AssetId = a.Id
    WHERE p.Number IS NOT NULL;

    -- Componentele: numarul parintelui (alocat acum sau inainte) cu sufixul /n.
    IF EXISTS (SELECT 1 FROM @Pending AS p JOIN fa.Asset AS parent ON parent.Id = p.ParentAssetId WHERE parent.InventoryNumber IS NULL)
        THROW 65113, N'Componenta primește numărul fișei părinte, care nu are încă număr de inventar.', 1;

    UPDATE p
    SET Number = CONCAT(parent.InventoryNumber, N'/', p.ComponentNo)
    FROM @Pending AS p
    JOIN fa.Asset AS parent ON parent.Id = p.ParentAssetId;

    UPDATE a
    SET InventoryNumber = p.Number, InventoryNumberAllocatedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN @Pending AS p ON p.AssetId = a.Id
    WHERE p.ParentAssetId IS NOT NULL;

    SELECT p.AssetId, p.Number AS InventoryNumber
    FROM @Pending AS p
    ORDER BY p.AssetId;
END;
