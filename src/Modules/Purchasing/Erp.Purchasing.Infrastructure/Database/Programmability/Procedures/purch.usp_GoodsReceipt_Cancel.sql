CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Cancel
    @CompanyId int,
    @Id        bigint,
    @ActorId   int
AS
BEGIN
    -- Anuleaza o ciorna de NIR (02.04, A4 3.7); un NIR validat se storneaza (A4.3). Legaturile in ciorna le dezactiveaza handlerul (IDocumentLinkService.DeactivateAsync),
    -- in aceeasi tranzactie, inainte sa citeasca sursele cu usp_GoodsReceipt_Sources. NIR numerotat nu exista in ciorna, deci anularea nu lasa goluri de numerotare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.GoodsReceipt WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'NIR-ul nu există.', 1;
    IF @Status NOT IN (1, 2)
        THROW 53301, N'Se anulează doar o ciornă de NIR; un NIR validat se stornează.', 1;

    UPDATE purch.GoodsReceipt SET [Status] = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;
    -- Costurile de import aplicate pe ciorna (A6 4.4) se elibereaza: liniile de cost (DVI, facturi auxiliare) se pot folosi pe alt NIR sau intr-un CA.
    DELETE FROM purch.LandedCostConsumption WHERE ReceiptId = @Id;
    DELETE c FROM purch.GoodsReceiptLineCost AS c JOIN purch.GoodsReceiptLine AS l ON l.Id = c.ReceiptLineId WHERE l.ReceiptId = @Id AND c.LandedCostId IS NULL;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.GoodsReceipt', @DocumentId = @Id,
        @FromStatus = @Status, @ToStatus = 9, @Reason = NULL, @UserId = @ActorId;
END;
