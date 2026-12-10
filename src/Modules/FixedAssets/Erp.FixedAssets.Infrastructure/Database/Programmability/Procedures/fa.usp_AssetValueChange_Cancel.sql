CREATE OR ALTER PROCEDURE fa.usp_AssetValueChange_Cancel
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- Anularea ciornei documentului de modificare a valorii (02.15 M4 2 regula 1): ramane in lista, in starea 9; legaturile ciornei le dezactiveaza
    -- aplicatia. 65015, 65405 (nu e ciorna), 65016. Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetValueChange WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Documentul nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65405, N'Se anulează numai o ciornă; documentul validat se stornează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

    UPDATE fa.AssetValueChange SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT Id, RowVersion FROM fa.AssetValueChange WHERE Id = @Id;
END;
