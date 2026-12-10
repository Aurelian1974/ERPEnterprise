CREATE OR ALTER PROCEDURE fa.usp_AssetRestructure_Cancel
    @CompanyId  int,
    @UserId     int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Renuntarea la ciorna compunerii sau descompunerii (02.15 M4 3.4): documentul ramane, anulat, cu liniile lui.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetRestructure WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Documentul de compunere sau descompunere nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65405, N'Se anulează numai ciorna; un document validat se stornează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați-l.', 1;

    UPDATE fa.AssetRestructure SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT Id, RowVersion FROM fa.AssetRestructure WHERE Id = @Id;
END;
