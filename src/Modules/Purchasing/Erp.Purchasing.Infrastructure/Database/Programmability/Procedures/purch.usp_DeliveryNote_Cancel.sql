CREATE OR ALTER PROCEDURE purch.usp_DeliveryNote_Cancel
    @CompanyId int,
    @Id        bigint,
    @ActorId   int
AS
BEGIN
    -- Anuleaza un aviz sosit (02.04, A4 3.1): doar daca nu are NIR legat, in ciorna sau validat (53317). Legaturile lui spre comanda (DELIVER) le dezactiveaza
    -- handlerul (IDocumentLinkService.DeactivateAsync), in aceeasi tranzactie. Intoarce comenzile din care venea, pentru reluarea starii lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.SupplierDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'Avizul nu există.', 1;
    IF @Status <> 1 OR EXISTS (SELECT 1 FROM core.DocumentLink AS d JOIN purch.SupplierDeliveryNoteLine AS l ON l.Id = d.SourceLineId
                               WHERE d.SourceDocumentType = 'Purchasing.SupplierDeliveryNote' AND l.NoteId = @Id AND d.State IN (1, 2))
        THROW 53317, N'Un aviz cu NIR legat sau deja anulat nu se mai anulează.', 1;

    UPDATE purch.SupplierDeliveryNote SET [Status] = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierDeliveryNote', @DocumentId = @Id,
        @FromStatus = @Status, @ToStatus = 9, @Reason = NULL, @UserId = @ActorId;

    SELECT DISTINCT d.SourceDocumentId AS OrderId
    FROM core.DocumentLink AS d
    WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.DestDocumentType = 'Purchasing.SupplierDeliveryNote' AND d.DestDocumentId = @Id;
END;
