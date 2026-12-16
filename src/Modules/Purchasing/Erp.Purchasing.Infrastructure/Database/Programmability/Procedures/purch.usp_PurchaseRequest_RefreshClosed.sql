CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_RefreshClosed
    @CompanyId int,
    @Id        bigint,
    @Reason    nvarchar(300) = NULL,
    @UserId    int
AS
BEGIN
    -- Referatul aprobat trece in „Inchis” (02.04 A2 3.1, starea 4) cand fiecare linie activa e preluata in necesar validat (NEED activ, State = 2) sau inchisa manual
    -- (core.DocumentLineClosure); legaturile din ciorna nu inchid referatul, pentru ca ciorna necesarului se mai poate anula. Intoarce starea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.PurchaseRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'Referatul nu există.', 1;

    IF @Status = 3 AND NOT EXISTS (
        SELECT 1
        FROM purch.PurchaseRequestLine AS l
        OUTER APPLY (SELECT SUM(d.Qty) AS Qty FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseRequest' AND d.SourceLineId = l.Id
                     AND d.ConsumptionGroup = 'NEED' AND d.State = 2) AS c
        OUTER APPLY (SELECT TOP (1) cl.ClosedQty FROM core.DocumentLineClosure AS cl WHERE cl.SourceDocumentType = 'Purchasing.PurchaseRequest'
                     AND cl.SourceLineId = l.Id AND cl.ConsumptionGroup = 'NEED' AND cl.ReopenedAt IS NULL) AS x
        WHERE l.RequestId = @Id AND l.LineStatus = 1
          AND ISNULL(l.ApprovedQty, l.Qty) * l.UomFactor - ISNULL(c.Qty, 0) - ISNULL(x.ClosedQty, 0) > 0)
    BEGIN
        UPDATE purch.PurchaseRequest SET [Status] = 4, ClosedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND CompanyId = @CompanyId;
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseRequest', @DocumentId = @Id,
            @FromStatus = 3, @ToStatus = 4, @Reason = @Reason, @UserId = @UserId;
        SET @Status = 4;
    END;

    SELECT @Status;
END;
