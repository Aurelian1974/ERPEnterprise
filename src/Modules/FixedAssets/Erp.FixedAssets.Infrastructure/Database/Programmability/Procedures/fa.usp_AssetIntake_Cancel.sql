CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_Cancel
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- Anularea unei ciorne de intrare (02.15 M2 3.4): antetul ramane, in starea 4; liniile, regimurile si fisele-ciorna se sterg (SQL-15, ciornele).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetIntake WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Intrarea nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65115, N'Doar o ciornă se anulează; intrarea validată se stornează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Intrarea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    DECLARE @Old core.BigIdList;
    INSERT INTO @Old (Id) SELECT AssetId FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id;
    DELETE FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id;
    DELETE b FROM fa.AssetBook AS b JOIN @Old AS o ON o.Id = b.AssetId;
    DELETE a FROM fa.Asset AS a JOIN @Old AS o ON o.Id = a.Id WHERE a.ParentAssetId IS NOT NULL AND a.Status = 0;
    DELETE a FROM fa.Asset AS a JOIN @Old AS o ON o.Id = a.Id WHERE a.Status = 0;

    UPDATE fa.AssetIntake SET Status = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    SELECT Id, RowVersion FROM fa.AssetIntake WHERE Id = @Id;
END;
