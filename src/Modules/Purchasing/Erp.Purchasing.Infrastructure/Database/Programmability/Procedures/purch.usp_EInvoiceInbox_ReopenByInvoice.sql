CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_ReopenByInvoice
    @CompanyId int,
    @InvoiceId bigint,
    @ActorId   int
AS
BEGIN
    -- Factura unui element a fost stornata intern sau anulata in ciorna (02.04, A5 4.11, A5-A12): elementul revine „Gata” ([Status] 4 = inregistrat -> 3 = Gata) pentru
    -- reinregistrare, fara factura. Intoarce elementele redeschise, carora handlerul le propune din nou sursele (R313): niciunul, cand factura nu vine din inbox.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Reopened TABLE (Id bigint PRIMARY KEY);
    UPDATE purch.EInvoiceInboxItem
    SET [Status] = 3, InvoiceId = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    OUTPUT inserted.Id INTO @Reopened
    WHERE CompanyId = @CompanyId AND InvoiceId = @InvoiceId AND [Status] = 4;

    -- SP-08, exceptie: jurnalul starilor se scrie numai prin core.usp_DocumentStatusLog_Write, care primeste cate un document; bucla are cate un pas pe element redeschis
    -- (de obicei unul singur).
    DECLARE @Id bigint = (SELECT MIN(Id) FROM @Reopened);
    WHILE @Id IS NOT NULL
    BEGIN
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.EInvoiceInboxItem', @DocumentId = @Id,
            @FromStatus = 4, @ToStatus = 3, @Reason = N'Factura a fost stornată sau anulată.', @UserId = @ActorId;
        SET @Id = (SELECT MIN(Id) FROM @Reopened WHERE Id > @Id);
    END;

    SELECT Id FROM @Reopened ORDER BY Id;
END;
