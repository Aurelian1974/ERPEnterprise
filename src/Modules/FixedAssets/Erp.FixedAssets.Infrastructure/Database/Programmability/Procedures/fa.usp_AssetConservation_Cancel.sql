CREATE OR ALTER PROCEDURE fa.usp_AssetConservation_Cancel
    @CompanyId  int,
    @UserId     int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Renuntarea la ciorna conservarii (02.15 M4 3.3): documentul ramane, anulat, cu liniile lui.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetConservation WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Conservarea nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65405, N'Se anulează numai ciorna; o conservare validată se stornează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Conservarea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    UPDATE fa.AssetConservation SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT Id, RowVersion FROM fa.AssetConservation WHERE Id = @Id;
END;
