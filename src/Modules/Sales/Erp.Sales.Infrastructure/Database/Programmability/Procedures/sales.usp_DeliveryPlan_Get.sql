CREATE OR ALTER PROCEDURE sales.usp_DeliveryPlan_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Planul de livrare (02.03, V4 3.4, ecranul v4-01): antetul cu vehiculul si capacitatea, opririle si avizele lor (cu UIT-ul), dispozitiile planului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.Id, p.Number, p.PlanDate, p.WarehouseId, p.VehicleId, v.PlateNo, v.CapacityKg, v.StrictCapacity, p.DriverUserId, p.DriverName,
           p.CarrierPartnerId, p.TrailerNo, p.[Status], p.TotalGrossWeightKg, p.TotalValueRon, p.Note, p.DispatchedAt, p.CompletedAt, p.RowVersion
    FROM sales.DeliveryPlan AS p LEFT JOIN sales.Vehicle AS v ON v.Id = p.VehicleId
    WHERE p.Id = @Id AND p.CompanyId = @CompanyId;

    SELECT s.Id, s.Seq, s.PartnerId, pa.Name AS PartnerName, s.DeliveryPointId, s.ArrivedAt, s.DeliveredAt
    FROM sales.DeliveryPlanStop AS s JOIN core.Partner AS pa ON pa.Id = s.PartnerId
    WHERE s.PlanId = @Id AND EXISTS (SELECT 1 FROM sales.DeliveryPlan AS p WHERE p.Id = @Id AND p.CompanyId = @CompanyId)
    ORDER BY s.Seq;

    SELECT d.Id, d.Number, d.DeliveryPlanStopId, d.PartnerId, d.[Status], d.GrossWeightKg, d.TotalAmountRon, d.ETransportStatus, d.Uit, d.UitValidUntil,
           d.VehicleNo
    FROM sales.SalesDeliveryNote AS d
    WHERE d.DeliveryPlanId = @Id AND d.CompanyId = @CompanyId
    ORDER BY d.DeliveryPlanStopId, d.Id;

    SELECT o.Id, o.Number, o.[Status], o.GrossWeightKg
    FROM sales.DeliveryOrder AS o
    WHERE o.DeliveryPlanId = @Id AND o.CompanyId = @CompanyId
    ORDER BY o.Id;
END;
