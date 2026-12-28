CREATE OR ALTER FUNCTION sales.fn_SalesOrderSigns
(
    @CompanyId int,
    @Today     date
)
RETURNS TABLE
AS
RETURN
    -- Semnele livrarilor deschise ale comenzilor confirmate (V3 11, V3.5), un rand pe comanda cu rest de livrat; lista si contoarele ei le citesc de aici (R258).
    -- „In risc” = o livrare cu data de risc (acoperirea calculata azi e dupa data promisa); „intarziata” = o livrare cu data promisa (sau ceruta, fara
    -- promisiune) trecuta.
    SELECT x.SalesOrderId, MIN(x.PromisedDate) AS FirstPromisedDate,
           MAX(CASE WHEN x.IsInReservationHorizon = 0 THEN 1 ELSE 0 END) AS OutsideHorizon,
           MAX(CASE WHEN s.PromiseRiskDate IS NOT NULL THEN 1 ELSE 0 END) AS AtRisk,
           MAX(CASE WHEN ISNULL(x.PromisedDate, x.RequestedDate) < @Today THEN 1 ELSE 0 END) AS IsLate
    FROM sales.fn_SalesOrderOpenSchedule(@CompanyId) AS x
    JOIN sales.SalesOrderSchedule AS s ON s.Id = x.ScheduleId
    WHERE x.OpenQtyBase > 0
    GROUP BY x.SalesOrderId;
