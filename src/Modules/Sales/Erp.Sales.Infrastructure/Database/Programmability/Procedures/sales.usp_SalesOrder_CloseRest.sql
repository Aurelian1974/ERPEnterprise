CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_CloseRest
    @CompanyId int,
    @Lines     nvarchar(max),
    @UserId    int
AS
BEGIN
    -- Inchiderea automata a restului unor linii de comanda (V3 4.8, V4 3.1 regula 4, 3.3): restul sub UnderDeliveryAutoClosePct dupa un aviz (motivul
    -- SUBPRAG, tip 2) sau lipsa de la pregatire cand clientul nu accepta livrari partiale ori ShortPickAction = 2 (motivul diferentei, tip 8).
    -- @Lines: [{LineId, ReasonId}]. Se inchide doar restul liber: cantitatile de pe avizele in ciorna si de pe dispozitiile deschise raman deschise. Se sar
    -- liniile comenzilor neconfirmate si cele fara rest liber.
    -- Starea comenzii o reface sales.usp_SalesOrder_SyncDelivered. Intoarce liniile inchise.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Closed TABLE (LineId bigint, SalesOrderId bigint, QtyBase decimal(19,6));
    UPDATE l SET ClosedQtyBase = l.QtyBase - ISNULL(dv.DeliveredQtyBase, 0) - ISNULL(dv.DraftQtyBase, 0) - ISNULL(dv.PreparingQtyBase, 0), ClosedReasonId = j.ReasonId, ClosedAt = SYSUTCDATETIME(), ClosedBy = @UserId
    OUTPUT inserted.Id, inserted.SalesOrderId, inserted.ClosedQtyBase - deleted.ClosedQtyBase INTO @Closed
    FROM sales.SalesOrderLine AS l
    JOIN OPENJSON(@Lines) WITH (LineId bigint, ReasonId int) AS j ON j.LineId = l.Id
    JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId
    JOIN sales.ReasonCode AS r ON r.Id = j.ReasonId AND r.Kind IN (2, 8)
    LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
    WHERE o.CompanyId = @CompanyId AND o.[Status] = 3 AND l.LineKind = 1
      AND l.ClosedQtyBase + ISNULL(dv.DeliveredQtyBase, 0) + ISNULL(dv.DraftQtyBase, 0) + ISNULL(dv.PreparingQtyBase, 0) < l.QtyBase;

    SELECT LineId, SalesOrderId, QtyBase FROM @Closed;
END;
