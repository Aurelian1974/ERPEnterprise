CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_ReopenByInvoice
    @CompanyId int,
    @InvoiceId bigint,
    @ActorId   int
AS
BEGIN
    -- Factura unui element a fost stornata intern sau anulata in ciorna (02.04, A5 4.11, A5-A12): elementul revine „Gata” pentru reinregistrare, fara factura. Fara element,
    -- nu face nimic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Reopened TABLE (Id bigint);
    UPDATE purch.EInvoiceInboxItem
    SET [Status] = 3, InvoiceId = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    OUTPUT inserted.Id INTO @Reopened
    WHERE CompanyId = @CompanyId AND InvoiceId = @InvoiceId AND [Status] = 4;

    DECLARE @Id bigint = (SELECT TOP (1) Id FROM @Reopened);
    IF @Id IS NOT NULL
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.EInvoiceInboxItem', @DocumentId = @Id,
            @FromStatus = 4, @ToStatus = 3, @Reason = N'Factura a fost stornată sau anulată.', @UserId = @ActorId;
END;
