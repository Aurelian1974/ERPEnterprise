CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_SetPromises
    @CompanyId int,
    @Id        bigint,
    @Schedules nvarchar(max)
AS
BEGIN
    -- Datele promise, data de risc si semnul de orizont pe livrarile comenzii (V3 3.9), calculate de aplicatie la confirmare, la revizie si la jobul de
    -- orizont. Doar livrarile comenzii date se schimba.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE s SET PromisedDate = j.PromisedDate, IsPromiseManual = ISNULL(j.IsPromiseManual, 0), PromiseRiskDate = j.PromiseRiskDate,
        IsInReservationHorizon = ISNULL(j.IsInReservationHorizon, 0), PromiseCalculatedAt = SYSUTCDATETIME()
    FROM sales.SalesOrderSchedule AS s
    JOIN sales.SalesOrderLine AS l ON l.Id = s.LineId
    JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId
    JOIN OPENJSON(ISNULL(@Schedules, N'[]')) WITH (ScheduleId bigint '$.ScheduleId', PromisedDate date '$.PromisedDate', IsPromiseManual bit '$.IsPromiseManual',
        PromiseRiskDate date '$.PromiseRiskDate', IsInReservationHorizon bit '$.IsInReservationHorizon') AS j ON j.ScheduleId = s.Id
    WHERE o.Id = @Id AND o.CompanyId = @CompanyId;
END;
