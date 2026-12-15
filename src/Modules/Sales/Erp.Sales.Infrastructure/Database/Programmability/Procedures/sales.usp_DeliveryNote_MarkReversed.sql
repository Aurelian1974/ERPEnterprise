CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_MarkReversed
    @CompanyId int,
    @Id        bigint,
    @UserId    int
AS
BEGIN
    -- Avizul stornat integral (toate liniile acoperite de AV-STO) trece in Stornat (8; V4 3.2, 3.8). Intoarce starea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE d SET [Status] = 8, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM sales.SalesDeliveryNote AS d
    WHERE d.Id = @Id AND d.CompanyId = @CompanyId AND d.IsReversal = 0 AND d.[Status] IN (3, 6, 7)
      AND NOT EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLine AS l
                      WHERE l.DeliveryNoteId = d.Id
                        AND l.QtyBase > ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x JOIN sales.SalesDeliveryNote AS xd ON xd.Id = x.DeliveryNoteId
                                                WHERE x.ReversalOfLineId = l.Id AND xd.[Status] = 3), 0));
    SELECT [Status] FROM sales.SalesDeliveryNote WHERE Id = @Id AND CompanyId = @CompanyId;
END;
