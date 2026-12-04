CREATE OR ALTER FUNCTION sales.fn_SalesOrderOpenSchedule (@CompanyId int)
RETURNS TABLE
AS
RETURN
    -- Restul deschis pe livrari al comenzilor confirmate (V3 3.9, 6; V4 3.3): cantitatea inchisa manual pe linie (ClosedQtyBase) se scade din ultimele livrari
    -- (de la cea mai tarzie spre cea mai devreme), iar cantitatea livrata net (avizele validate minus stornarile, sales.fn_SalesOrderLineDelivery) din primele
    -- (de la cea mai devreme). Avizele in ciorna nu scad cererea: marfa e inca in stoc, rezervata.
    SELECT x.SalesOrderId, x.LineId, x.ScheduleId, x.ItemVariantId, x.WarehouseId, x.RequestedDate, x.PromisedDate, x.IsInReservationHorizon, x.QtyBase,
           CASE WHEN x.QtyBase - c.ClosedPart - d.DeliveredPart < 0 THEN 0 ELSE x.QtyBase - c.ClosedPart - d.DeliveredPart END AS OpenQtyBase,
           x.LineQtyBase, x.UomId, x.Qty
    FROM (
        SELECT o.Id AS SalesOrderId, l.Id AS LineId, s.Id AS ScheduleId, l.ItemVariantId, ISNULL(l.WarehouseId, o.WarehouseId) AS WarehouseId, s.RequestedDate,
               s.PromisedDate, s.IsInReservationHorizon, s.QtyBase, s.Qty, l.ClosedQtyBase, l.QtyBase AS LineQtyBase, l.UomId,
               ISNULL(dv.DeliveredQtyBase, 0) AS DeliveredQtyBase,
               ISNULL(SUM(s.QtyBase) OVER (PARTITION BY s.LineId ORDER BY s.Seq DESC ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS LaterQtyBase,
               ISNULL(SUM(s.QtyBase) OVER (PARTITION BY s.LineId ORDER BY s.Seq ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS EarlierQtyBase
        FROM sales.SalesOrder AS o
        JOIN sales.SalesOrderLine AS l ON l.SalesOrderId = o.Id AND l.LineKind = 1
        JOIN sales.SalesOrderSchedule AS s ON s.LineId = l.Id
        LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
        WHERE o.CompanyId = @CompanyId AND o.[Status] = 3
    ) AS x
    CROSS APPLY (SELECT CASE WHEN x.ClosedQtyBase - x.LaterQtyBase <= 0 THEN 0
                             WHEN x.ClosedQtyBase - x.LaterQtyBase >= x.QtyBase THEN x.QtyBase
                             ELSE x.ClosedQtyBase - x.LaterQtyBase END AS ClosedPart) AS c
    CROSS APPLY (SELECT CASE WHEN x.DeliveredQtyBase - x.EarlierQtyBase <= 0 THEN 0
                             WHEN x.DeliveredQtyBase - x.EarlierQtyBase >= x.QtyBase THEN x.QtyBase
                             ELSE x.DeliveredQtyBase - x.EarlierQtyBase END AS DeliveredPart) AS d;
