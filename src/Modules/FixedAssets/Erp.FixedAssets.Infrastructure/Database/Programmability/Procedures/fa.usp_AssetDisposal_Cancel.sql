CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_Cancel
    @CompanyId  int,
    @UserId     int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Renuntarea la ciorna iesirii (02.15 M5 3.1): documentul ramane, anulat, cu liniile lui; fisele se pot alege pe alta iesire.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetDisposal WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Ieșirea nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65405, N'Se anulează numai ciorna; o ieșire validată se stornează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Ieșirea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    UPDATE fa.AssetDisposal SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT Id, RowVersion FROM fa.AssetDisposal WHERE Id = @Id;
END;
