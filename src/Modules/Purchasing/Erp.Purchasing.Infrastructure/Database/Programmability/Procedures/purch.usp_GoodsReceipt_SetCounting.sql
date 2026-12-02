CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_SetCounting
    @CompanyId int,
    @Id        bigint,
    @ActorId   int
AS
BEGIN
    -- „Termina numararea” (02.04, A4 3.7, 4.3 pasul 3): NIR-ul din „In numarare” (2) trece in ciorna (1) si isi fixeaza momentul numararii. Alta stare: 53301; NIR lipsa: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.GoodsReceipt WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'NIR-ul nu există.', 1;
    IF @Status <> 2
        THROW 53301, N'Numărarea se încheie doar pentru un NIR „În numărare”.', 1;

    UPDATE purch.GoodsReceipt SET [Status] = 1, CountingClosedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.GoodsReceipt', @DocumentId = @Id,
        @FromStatus = 2, @ToStatus = 1, @Reason = N'Numărare încheiată', @UserId = @ActorId;

    SELECT RowVersion FROM purch.GoodsReceipt WHERE Id = @Id;
END;
