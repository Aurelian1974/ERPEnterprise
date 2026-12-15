CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_List
    @CompanyId    int,
    @UserId       int,
    @Today        date,
    @Status       tinyint = NULL,
    @PartnerId    int = NULL,
    @SalesOrderId bigint = NULL,
    @Search       nvarchar(50) = NULL,
    @DeliveryOrderId bigint = NULL,
    @DeliveryPlanId  bigint = NULL
AS
BEGIN
    -- Avizele firmei (02.03, V4 3.2, ecranul v4-06), stornarile incluse, pe portofoliul utilizatorului; cele mai noi primele (cel mult 500).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    SELECT TOP (500) d.Id, d.Number, d.DocDate, tt.Code AS TransactionCode, d.IsReversal, d.ReversalOfId, d.PartnerId, pa.Name AS PartnerName, d.WarehouseId,
           d.CurrencyCode, d.NetAmount, d.TotalAmount, d.TotalAmountRon, d.[Status], d.ETransportStatus, d.Uit, d.DeliveryOrderId, d.DeliveryPlanId,
           CAST(CASE WHEN d.ConsignmentWarehouseId IS NULL THEN 0 ELSE 1 END AS bit) AS IsConsignment, d.DeliveredAt
    FROM sales.SalesDeliveryNote AS d
    JOIN core.TransactionType AS tt ON tt.Id = d.TransactionTypeId
    JOIN core.Partner AS pa ON pa.Id = d.PartnerId
    WHERE d.CompanyId = @CompanyId AND (@Status IS NULL OR d.[Status] = @Status) AND (@PartnerId IS NULL OR d.PartnerId = @PartnerId)
      AND (@SalesOrderId IS NULL OR EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLine AS l JOIN sales.SalesOrderLine AS ol ON ol.Id = l.SalesOrderLineId
                                            WHERE l.DeliveryNoteId = d.Id AND ol.SalesOrderId = @SalesOrderId))
      AND (@DeliveryOrderId IS NULL OR d.DeliveryOrderId = @DeliveryOrderId) AND (@DeliveryPlanId IS NULL OR d.DeliveryPlanId = @DeliveryPlanId)
      AND (@Search IS NULL OR d.Number LIKE N'%' + @Search + N'%' OR pa.Name LIKE N'%' + @Search + N'%' OR d.VehicleNo LIKE N'%' + @Search + N'%')
      AND (@Scope = 1 OR d.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today)))
    ORDER BY d.DocDate DESC, d.Id DESC;
END;
