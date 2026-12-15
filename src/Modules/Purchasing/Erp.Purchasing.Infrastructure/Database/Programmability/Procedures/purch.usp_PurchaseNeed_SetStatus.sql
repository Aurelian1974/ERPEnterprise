CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_SetStatus
    @CompanyId int,
    @Id        bigint,
    @Status    tinyint,
    @UserId    int
AS
BEGIN
    -- Anularea unei ciorne (9) sau inchiderea necesarului (4); liniile nu mai sunt deschise.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Old tinyint = (SELECT [Status] FROM purch.PurchaseNeed WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Old IS NULL OR (@Status = 9 AND @Old <> 1)
        THROW 53102, N'Necesarul nu există sau nu mai e în ciornă.', 1;
    UPDATE purch.PurchaseNeed SET [Status] = @Status WHERE Id = @Id;
    UPDATE purch.PurchaseNeedLine SET IsOpen = 0 WHERE NeedId = @Id;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseNeed', @DocumentId = @Id,
        @FromStatus = @Old, @ToStatus = @Status, @Reason = NULL, @UserId = @UserId;
END;
