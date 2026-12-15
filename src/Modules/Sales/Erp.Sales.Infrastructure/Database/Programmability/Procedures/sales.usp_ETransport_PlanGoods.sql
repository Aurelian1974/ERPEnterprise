CREATE OR ALTER PROCEDURE sales.usp_ETransport_PlanGoods
    @CompanyId      int,
    @DeliveryPlanId bigint
AS
BEGIN
    -- Incarcatura vehiculului pe cursa (02.03, V4 3.7, regula cu ThresholdBasis = 1): marfa avizelor planului (validate, plecate sau livrate, nestornate),
    -- pe linii, cu codul NC, masa bruta si valoarea fara TVA in lei (la consignatie, costul).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT d.Id AS DeliveryNoteId, i.CnCode, CAST(ISNULL(i.GrossWeightKg, 0) * l.QtyBase AS decimal(19,3)) AS GrossWeightKg,
           CASE WHEN d.ConsignmentWarehouseId IS NOT NULL THEN ISNULL(l.CostAmountRon, 0) ELSE l.NetAmountRon END AS ValueRon
    FROM sales.SalesDeliveryNote AS d
    JOIN sales.SalesDeliveryNoteLine AS l ON l.DeliveryNoteId = d.Id
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    WHERE d.CompanyId = @CompanyId AND d.DeliveryPlanId = @DeliveryPlanId AND d.IsReversal = 0 AND d.[Status] IN (3, 6, 7);
END;
