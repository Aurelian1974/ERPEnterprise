CREATE OR ALTER PROCEDURE fa.usp_Construction_Cancel
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- Anularea investitiei in curs (02.15 M2 3.5): doar activa si fara costuri active (65120); ramane in registru, in starea 9, cu numarul ei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.ConstructionInProgress WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Investiția nu există în firma curentă.', 1;
    IF @Status <> 1 OR EXISTS (SELECT 1 FROM fa.ConstructionCost WHERE ConstructionId = @Id AND Status = 2)
        THROW 65120, N'Se anulează doar o investiție fără costuri și fără decontări; stornați întâi costurile.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Investiția a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    UPDATE fa.ConstructionInProgress SET Status = 9, CancelledAt = SYSUTCDATETIME(), CancelledBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    SELECT Id, RowVersion FROM fa.ConstructionInProgress WHERE Id = @Id;
END;
