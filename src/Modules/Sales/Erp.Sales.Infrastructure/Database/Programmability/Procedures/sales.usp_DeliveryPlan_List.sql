CREATE OR ALTER PROCEDURE sales.usp_DeliveryPlan_List
    @CompanyId   int,
    @FromDate    date = NULL,
    @ToDate      date = NULL,
    @WarehouseId int = NULL,
    @Status      tinyint = NULL
AS
BEGIN
    -- Planurile de livrare (02.03, V4 3.4, ecranul v4-01 „De livrat azi”), cu vehiculul, numarul de opriri si de avize, masa si valoarea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (500) p.Id, p.Number, p.PlanDate, p.WarehouseId, p.VehicleId, v.PlateNo, v.CapacityKg, p.DriverName, p.[Status], p.TotalGrossWeightKg,
           p.TotalValueRon,
           (SELECT COUNT(*) FROM sales.DeliveryPlanStop AS s WHERE s.PlanId = p.Id) AS StopCount,
           (SELECT COUNT(*) FROM sales.SalesDeliveryNote AS d WHERE d.DeliveryPlanId = p.Id) AS NoteCount
    FROM sales.DeliveryPlan AS p LEFT JOIN sales.Vehicle AS v ON v.Id = p.VehicleId
    WHERE p.CompanyId = @CompanyId AND (@FromDate IS NULL OR p.PlanDate >= @FromDate) AND (@ToDate IS NULL OR p.PlanDate <= @ToDate)
      AND (@WarehouseId IS NULL OR p.WarehouseId = @WarehouseId) AND (@Status IS NULL OR p.[Status] = @Status)
    ORDER BY p.PlanDate DESC, p.Id DESC;
END;
