CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Withdraw
    @CompanyId int,
    @Id        bigint,
    @Reason    nvarchar(500) = NULL,
    @ActorId   int
AS
BEGIN
    -- Retrage o comanda in ciorna (02.04, A3 3.2): din „De aprobat” (retrasa de autor) sau din „Aprobata” (netrimisa). Aprobarile de pana acum se pierd:
    -- la retrimitere nivelurile se recalculeaza, iar jurnalul ramane (doar adaugare). Alta stare: 53201; lipseste: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.PurchaseOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'Comanda nu există.', 1;
    IF @Status NOT IN (2, 5)
        THROW 53201, N'Doar o comandă „De aprobat” sau „Aprobată” se poate retrage în ciornă.', 1;

    UPDATE purch.PurchaseOrder
    SET [Status] = 1, RequiredLevel = 0, CurrentLevel = 0, ApprovedNetAmountRon = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;

    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @Id,
        @FromStatus = @Status, @ToStatus = 1, @Reason = @Reason, @UserId = @ActorId;

    SELECT Id, Number, [Status], RowVersion FROM purch.PurchaseOrder WHERE Id = @Id;
END;
