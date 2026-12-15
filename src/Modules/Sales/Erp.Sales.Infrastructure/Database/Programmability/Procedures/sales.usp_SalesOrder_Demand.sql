CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Demand
    @CompanyId     int = NULL,
    @Mode          tinyint,
    @ItemVariantIds nvarchar(max) = NULL,
    @ItemVariantId int = NULL,
    @WarehouseId   int = NULL,
    @PartnerId     int = NULL,
    @PromisedUpTo  date = NULL,
    @IncludeOnHold bit = 0,
    @From          date = NULL,
    @To            date = NULL,
    @Id            bigint = NULL
AS
BEGIN
    -- Cererea deschisa a comenzilor confirmate, citita de alte module (V3 6; SQL-16):
    -- 1 ISalesOrderDemand: restul pe livrari pentru variantele date (si gestiune), cu semnul de rezervare (in orizont) si de credit;
    -- 2 ISalesOrderQueries.GetOpenLines: livrarile deschise ale unei gestiuni cu data promisa (sau ceruta) pana la @PromisedUpTo, fara cele oprite (credit,
    --   avans) daca nu se cer explicit; restul in UM liniei proportional;
    -- 3 ISalesOrderQueries.Get: rezumatul comenzii (@Id, fara filtru de firma: apelantul e in firma comenzii);
    -- 4 IProjectedFlowSource: iesirile neacoperite de rezervare (livrarile din afara orizontului) pe zi, intre @From si @To.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT x.SalesOrderId, o.Number, x.ScheduleId, o.PartnerId, x.ItemVariantId, x.WarehouseId, x.OpenQtyBase, x.RequestedDate AS RequiredDate,
               x.IsInReservationHorizon AS IsReserved, o.CreditHold AS IsOnCreditHold
        FROM sales.fn_SalesOrderOpenSchedule(@CompanyId) AS x
        JOIN sales.SalesOrder AS o ON o.Id = x.SalesOrderId
        WHERE x.OpenQtyBase > 0 AND x.ItemVariantId IN (SELECT CAST([value] AS int) FROM OPENJSON(ISNULL(@ItemVariantIds, N'[]')))
          AND (@WarehouseId IS NULL OR x.WarehouseId = @WarehouseId)
        ORDER BY x.RequestedDate, x.SalesOrderId, x.ScheduleId;
    ELSE IF @Mode = 2
        SELECT x.SalesOrderId, o.Number, x.LineId, x.ScheduleId, o.PartnerId, o.DeliveryPointId, x.ItemVariantId, x.UomId,
               CAST(x.Qty * x.OpenQtyBase / x.QtyBase AS decimal(19,6)) AS OpenQty, x.OpenQtyBase, x.RequestedDate, x.PromisedDate, l.MinShelfLifeDays,
               o.CreditHold, o.AdvanceHold, o.ReservationPriority AS Priority
        FROM sales.fn_SalesOrderOpenSchedule(@CompanyId) AS x
        JOIN sales.SalesOrder AS o ON o.Id = x.SalesOrderId
        JOIN sales.SalesOrderLine AS l ON l.Id = x.LineId
        WHERE x.OpenQtyBase > 0 AND x.WarehouseId = @WarehouseId AND ISNULL(x.PromisedDate, x.RequestedDate) <= @PromisedUpTo
          AND (@PartnerId IS NULL OR o.PartnerId = @PartnerId)
          AND o.ApprovalHold = 0 -- revizia peste valoarea aprobata asteapta aprobarea (V3.3), chiar si pentru cine vede semnele
          AND (@IncludeOnHold = 1 OR (o.CreditHold = 0 AND o.AdvanceHold = 0))
        ORDER BY o.ReservationPriority, ISNULL(x.PromisedDate, x.RequestedDate), o.Number, l.[LineNo];
    ELSE IF @Mode = 3
        SELECT Id, CompanyId, Number, [Status], PartnerId, DeliveryPointId, WarehouseId, CurrencyCode, CustomerOrderRef, CustomerOrderDate, PaymentTermDays,
               CreditHold, AdvanceHold, NoteToWarehouse
        FROM sales.SalesOrder WHERE Id = @Id;
    ELSE IF @Mode = 4
        -- Livrarile intarziate (ceruta inainte de @From) apasa pe prima zi.
        SELECT d.[Date], CAST(0 AS decimal(19,6)) AS Incoming, SUM(x.OpenQtyBase) AS Outgoing, MIN(o.Number) AS Reference,
               CAST(MAX(CAST(o.CreditHold AS tinyint)) AS bit) AS IsFlagged
        FROM sales.fn_SalesOrderOpenSchedule(@CompanyId) AS x
        JOIN sales.SalesOrder AS o ON o.Id = x.SalesOrderId
        CROSS APPLY (SELECT CASE WHEN x.RequestedDate < @From THEN @From ELSE x.RequestedDate END AS [Date]) AS d
        WHERE x.OpenQtyBase > 0 AND x.IsInReservationHorizon = 0 AND x.ItemVariantId = @ItemVariantId AND x.WarehouseId = @WarehouseId
          AND x.RequestedDate <= @To
        GROUP BY x.SalesOrderId, d.[Date]
        ORDER BY d.[Date];
END;
