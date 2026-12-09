CREATE OR ALTER PROCEDURE fa.usp_AssetCommissioning_Cancel
    @CompanyId  int,
    @UserId     int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Renuntarea la ciorna PIF-ului (02.15 M2 3.7): documentul ramane, anulat, cu fisele si comisia lui; legaturile le dezactiveaza aplicatia.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetCommissioning WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'PIF-ul nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65118, N'Se anulează numai ciorna; un PIF validat se stornează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'PIF-ul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

    UPDATE fa.AssetCommissioning SET Status = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT Id, RowVersion FROM fa.AssetCommissioning WHERE Id = @Id;
END;
