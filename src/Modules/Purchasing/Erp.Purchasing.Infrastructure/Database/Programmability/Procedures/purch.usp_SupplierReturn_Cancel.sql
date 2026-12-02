CREATE OR ALTER PROCEDURE purch.usp_SupplierReturn_Cancel
    @CompanyId int,
    @Id        bigint,
    @ActorId   int
AS
BEGIN
    -- Anularea unei ciorne de retur (02.04, A4 3.5); legaturile RETURN le dezactiveaza handlerul in aceeasi tranzactie. Un retur validat nu se anuleaza: 53016; lipsa: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.SupplierReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'Returul nu există.', 1;
    IF @Status <> 1
        THROW 53016, N'Doar o ciornă de retur se poate anula.', 1;

    UPDATE purch.SupplierReturn SET [Status] = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierReturn', @DocumentId = @Id,
        @FromStatus = 1, @ToStatus = 9, @Reason = NULL, @UserId = @ActorId;
END;
