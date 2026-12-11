CREATE OR ALTER PROCEDURE fa.usp_InUseOperation_Cancel
    @CompanyId  int,
    @UserId     int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Anularea ciornei unei miscari sau iesiri din folosinta (02.15 M6 3.2, 3.3): numai ciorna (65750), cu versiunea (65016). Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion
    FROM fa.InUseOperation WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Documentul nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65750, N'Numai ciorna se anulează; documentul validat se stornează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați-l.', 1;

    UPDATE fa.InUseOperation SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT Id, RowVersion FROM fa.InUseOperation WHERE Id = @Id;
END;
