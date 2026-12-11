CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Cancel
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- Anularea inventarului in ciorna sau in desfasurare (02.15 M7 3.1; pasul M7.1); liniile si constatarile raman pentru istoric. 65850 inventarul
    -- e validat sau inchis, 65016 versiunea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetCount WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există în firma curentă.', 1;
    IF @Status NOT IN (1, 2)
        THROW 65850, N'Inventarul validat sau închis nu se mai anulează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Inventarul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

    UPDATE fa.AssetCount SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    SELECT RowVersion FROM fa.AssetCount WHERE Id = @Id;
END;
