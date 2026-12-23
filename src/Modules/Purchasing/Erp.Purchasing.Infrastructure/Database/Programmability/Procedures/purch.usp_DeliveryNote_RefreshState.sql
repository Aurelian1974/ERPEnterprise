CREATE OR ALTER PROCEDURE purch.usp_DeliveryNote_RefreshState
    @CompanyId int,
    @Ids       core.BigIdList READONLY,
    @ActorId   int
AS
BEGIN
    -- Starea avizelor din @Ids (lista de identificatori, core.BigIdList) dupa schimbarea legaturilor RECEIVE (02.04, A4 3.1): 3 Receptionat cand toate liniile au restul consumat sau inchis, 2 In
    -- receptie cand exista legaturi (ciorna sau active) si ramane rest, 1 Sosit fara legaturi. Avizul anulat nu se atinge. Se apeleaza in tranzactia care schimba legaturile.
    -- Cifrele (SP-29): SupplierDeliveryNote.Status 1 Sosit, 2 In receptie, 3 Receptionat, 9 Anulat; core.DocumentLink.State: 1 legatura in ciorna, 2 activa (0 inactiva).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Changes TABLE (Id bigint NOT NULL PRIMARY KEY, OldStatus tinyint NOT NULL, NewStatus tinyint NOT NULL);
    INSERT INTO @Changes (Id, OldStatus, NewStatus)
    SELECT n.Id, n.[Status],
           CASE WHEN x.Rest <= 0 THEN 3 WHEN x.Linked > 0 THEN 2 ELSE 1 END
    FROM purch.SupplierDeliveryNote AS n
    CROSS APPLY (
        SELECT SUM(CASE WHEN l.QtyBase - c.Used - c.Closed > 0 THEN l.QtyBase - c.Used - c.Closed ELSE 0 END) AS Rest, SUM(c.Linked) AS Linked
        FROM purch.SupplierDeliveryNoteLine AS l
        CROSS APPLY (SELECT ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.SupplierDeliveryNote' AND d.SourceLineId = l.Id
                                      AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2), 0) AS Used,
                            ISNULL((SELECT z.ClosedQty FROM core.DocumentLineClosure AS z WHERE z.SourceDocumentType = 'Purchasing.SupplierDeliveryNote' AND z.SourceLineId = l.Id
                                      AND z.ConsumptionGroup = 'RECEIVE' AND z.ReopenedAt IS NULL), 0) AS Closed,
                            ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.SupplierDeliveryNote' AND d.SourceLineId = l.Id
                                      AND d.ConsumptionGroup = 'RECEIVE' AND d.State IN (1, 2)), 0) AS Linked) AS c
        WHERE l.NoteId = n.Id) AS x
    WHERE n.CompanyId = @CompanyId AND n.[Status] <> 9 AND n.Id IN (SELECT i.Id FROM @Ids AS i);

    UPDATE n SET [Status] = c.NewStatus, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM purch.SupplierDeliveryNote AS n JOIN @Changes AS c ON c.Id = n.Id WHERE c.NewStatus <> c.OldStatus;

    DECLARE @Id bigint, @Old tinyint, @New tinyint;
    DECLARE changed CURSOR LOCAL FAST_FORWARD FOR SELECT Id, OldStatus, NewStatus FROM @Changes WHERE NewStatus <> OldStatus;
    OPEN changed;
    FETCH NEXT FROM changed INTO @Id, @Old, @New;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierDeliveryNote', @DocumentId = @Id,
            @FromStatus = @Old, @ToStatus = @New, @Reason = NULL, @UserId = @ActorId;
        FETCH NEXT FROM changed INTO @Id, @Old, @New;
    END;
    CLOSE changed;
    DEALLOCATE changed;
END;
