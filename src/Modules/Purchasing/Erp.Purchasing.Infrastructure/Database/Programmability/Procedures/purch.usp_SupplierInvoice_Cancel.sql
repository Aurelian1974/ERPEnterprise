CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Cancel
    @CompanyId int,
    @Id        bigint,
    @ActorId   int
AS
BEGIN
    -- Anularea unei ciorne de factura (02.04, A5 3.4); legaturile in ciorna le dezactiveaza handlerul in aceeasi tranzactie. Nimic nu se sterge (regula 6).
    -- Factura validata se storneaza, nu se anuleaza: 53403; lipsa: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'Factura nu există.', 1;
    IF @Status NOT IN (1, 2)
        THROW 53403, N'Doar o ciornă de factură se poate anula; o factură validată se stornează.', 1;

    UPDATE purch.SupplierInvoice SET [Status] = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierInvoice', @DocumentId = @Id,
        @FromStatus = @Status, @ToStatus = 9, @Reason = NULL, @UserId = @ActorId;
END;
