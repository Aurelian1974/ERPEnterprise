CREATE OR ALTER PROCEDURE sales.usp_DeliveryOrder_List
    @CompanyId   int,
    @Status      tinyint = NULL,
    @WarehouseId int = NULL,
    @PlannedDate date = NULL,
    @Search      nvarchar(50) = NULL
AS
BEGIN
    -- Dispozitiile de livrare ale firmei (02.03, V4 3.1, ecranul v4-02), cu numarul de linii si clienti, cerutul, pregatitul si masa; cele mai noi primele.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (500) o.Id, o.Number, o.DocDate, o.WarehouseId, o.PlannedDate, o.DeliveryPlanId, o.AssignedToUserId, au.DisplayName AS AssignedToName,
           o.Priority, o.[Status], o.NeedsRework, o.OrderChanged, o.GrossWeightKg,
           (SELECT COUNT(*) FROM sales.DeliveryOrderLine AS l WHERE l.DeliveryOrderId = o.Id) AS LineCount,
           (SELECT COUNT(DISTINCT l.PartnerId) FROM sales.DeliveryOrderLine AS l WHERE l.DeliveryOrderId = o.Id) AS CustomerCount,
           ISNULL((SELECT SUM(l.QtyRequested) FROM sales.DeliveryOrderLine AS l WHERE l.DeliveryOrderId = o.Id), 0) AS QtyRequested,
           ISNULL((SELECT SUM(l.QtyPicked) FROM sales.DeliveryOrderLine AS l WHERE l.DeliveryOrderId = o.Id), 0) AS QtyPicked
    FROM sales.DeliveryOrder AS o
    LEFT JOIN core.[User] AS au ON au.Id = o.AssignedToUserId
    WHERE o.CompanyId = @CompanyId AND (@Status IS NULL OR o.[Status] = @Status) AND (@WarehouseId IS NULL OR o.WarehouseId = @WarehouseId)
      AND (@PlannedDate IS NULL OR o.PlannedDate = @PlannedDate)
      AND (@Search IS NULL OR o.Number LIKE N'%' + @Search + N'%'
           OR EXISTS (SELECT 1 FROM sales.DeliveryOrderLine AS l JOIN core.Partner AS p ON p.Id = l.PartnerId
                      WHERE l.DeliveryOrderId = o.Id AND p.Name LIKE N'%' + @Search + N'%'))
    ORDER BY o.PlannedDate DESC, o.Id DESC;
END;
