CREATE OR ALTER FUNCTION sales.fn_SalesOrderOpenSchedule (@CompanyId int)
RETURNS TABLE
AS
RETURN
    -- Restul deschis pe livrari al comenzilor confirmate (V3 3.9, 6): cantitatea inchisa manual pe linie (ClosedQtyBase) se scade din ultimele livrari
    -- (de la cea mai tarzie spre cea mai devreme). Livrarile din V4 se vor scadea tot aici, din legaturile grupului DELIVER.
    SELECT x.SalesOrderId, x.LineId, x.ScheduleId, x.ItemVariantId, x.WarehouseId, x.RequestedDate, x.PromisedDate, x.IsInReservationHorizon, x.QtyBase,
           x.QtyBase - CASE WHEN x.ClosedQtyBase - x.LaterQtyBase <= 0 THEN 0
                            WHEN x.ClosedQtyBase - x.LaterQtyBase >= x.QtyBase THEN x.QtyBase
                            ELSE x.ClosedQtyBase - x.LaterQtyBase END AS OpenQtyBase,
           x.LineQtyBase, x.UomId, x.Qty
    FROM (
        SELECT o.Id AS SalesOrderId, l.Id AS LineId, s.Id AS ScheduleId, l.ItemVariantId, ISNULL(l.WarehouseId, o.WarehouseId) AS WarehouseId, s.RequestedDate,
               s.PromisedDate, s.IsInReservationHorizon, s.QtyBase, s.Qty, l.ClosedQtyBase, l.QtyBase AS LineQtyBase, l.UomId,
               ISNULL(SUM(s.QtyBase) OVER (PARTITION BY s.LineId ORDER BY s.Seq DESC ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS LaterQtyBase
        FROM sales.SalesOrder AS o
        JOIN sales.SalesOrderLine AS l ON l.SalesOrderId = o.Id AND l.LineKind = 1
        JOIN sales.SalesOrderSchedule AS s ON s.LineId = l.Id
        WHERE o.CompanyId = @CompanyId AND o.[Status] = 3
    ) AS x;
