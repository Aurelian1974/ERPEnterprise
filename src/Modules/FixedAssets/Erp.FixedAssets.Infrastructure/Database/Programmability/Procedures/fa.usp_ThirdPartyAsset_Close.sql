CREATE OR ALTER PROCEDURE fa.usp_ThirdPartyAsset_Close
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @Status      tinyint,
    @ReturnedOn  date = NULL,
    @RowVersion  binary(8)
AS
BEGIN
    -- Restituirea (Status 2, cu data, nu inaintea intrarii) sau anularea unei inregistrari gresite (Status 9) a bunului tertului (02.15 M6 3.6; pasul
    -- M6.7). 65764 bunul nu e in evidenta, 65756 data restituirii, 65016 versiunea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current tinyint, @Version binary(8), @Received date;
    SELECT @Current = Status, @Version = RowVersion, @Received = ReceivedOn
    FROM fa.ThirdPartyAsset WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 65015, N'Bunul terțului nu există în firma curentă.', 1;
    IF @Current <> 1
        THROW 65764, N'Bunul terțului nu mai este în evidență.', 1;
    IF @Version <> @RowVersion
        THROW 65016, N'Bunul terțului a fost modificat între timp de alt utilizator; reîncărcați fișa.', 1;
    IF @Status NOT IN (2, 9) OR (@Status = 2 AND (@ReturnedOn IS NULL OR @ReturnedOn < @Received))
        THROW 65756, N'Data restituirii lipsește sau este înaintea intrării.', 1;

    UPDATE fa.ThirdPartyAsset
    SET Status = @Status, ReturnedOn = CASE WHEN @Status = 2 THEN @ReturnedOn END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    SELECT RowVersion FROM fa.ThirdPartyAsset WHERE Id = @Id;
END;
