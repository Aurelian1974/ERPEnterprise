CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_RefreshState
    @CompanyId int,
    @Id        bigint,
    @ActorId   int,
    @Return    bit = 1
AS
BEGIN
    -- Recalculeaza starea de „primit” a unei comenzi (02.04, A3 3.2, 4.7): restul fiecarei linii = cantitatea de baza − primita (RECEIVE activ) − inchisa
    -- manual. Linia fara rest e inchisa (IsClosed), iar livrarile ei nu mai sunt deschise. O comanda Trimisa sau Confirmata cu toate liniile inchise devine
    -- „Inchisa”; una Inchisa cu o linie redeschisa revine in „Confirmata”. Se apeleaza in tranzactia care schimba legaturile, inchiderile sau continutul.
    -- Intoarce starea veche si cea noua (doar cu @Return = 1; apelurile din alte proceduri nu vor un set de rezultate in plus).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.PurchaseOrder WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        RETURN;

    UPDATE l
    SET IsClosed = CASE WHEN l.QtyBase - x.Received - x.Closed <= 0 THEN 1 ELSE 0 END
    FROM purch.PurchaseOrderLine AS l
    CROSS APPLY (SELECT ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id
                                  AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2), 0) AS Received,
                        ISNULL((SELECT c.ClosedQty FROM core.DocumentLineClosure AS c WHERE c.SourceDocumentType = 'Purchasing.PurchaseOrder' AND c.SourceLineId = l.Id
                                  AND c.ConsumptionGroup = 'RECEIVE' AND c.ReopenedAt IS NULL), 0) AS Closed) AS x
    WHERE l.OrderId = @Id AND l.IsClosed <> CASE WHEN l.QtyBase - x.Received - x.Closed <= 0 THEN 1 ELSE 0 END;

    DECLARE @AllClosed bit = CASE WHEN NOT EXISTS (SELECT 1 FROM purch.PurchaseOrderLine WHERE OrderId = @Id AND IsClosed = 0) THEN 1 ELSE 0 END;
    DECLARE @NewStatus tinyint = CASE WHEN @Status IN (3, 6) AND @AllClosed = 1 THEN 4 WHEN @Status = 4 AND @AllClosed = 0 THEN 3 ELSE @Status END;

    UPDATE s SET IsOpen = CASE WHEN l.IsClosed = 1 OR @NewStatus IN (4, 9) THEN 0 ELSE 1 END
    FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId
    WHERE l.OrderId = @Id AND s.IsOpen <> CASE WHEN l.IsClosed = 1 OR @NewStatus IN (4, 9) THEN 0 ELSE 1 END;

    IF @NewStatus <> @Status
    BEGIN
        UPDATE purch.PurchaseOrder SET [Status] = @NewStatus, ClosedAt = CASE WHEN @NewStatus = 4 THEN SYSUTCDATETIME() END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id;
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @Id,
            @FromStatus = @Status, @ToStatus = @NewStatus, @Reason = NULL, @UserId = @ActorId;
    END;

    IF @Return = 1
        SELECT @Status AS OldStatus, @NewStatus AS NewStatus;
END;
