CREATE OR ALTER PROCEDURE inv.usp_Reconciliation_PendingEvents
    @CompanyId int
AS
BEGIN
    -- Cauza „mișcări fără notă” a concordantei (02.05, S7 3.3): evenimentele de stoc din outbox inca neprocesate (nepublicate sau in reincercare),
    -- pe gestiunile din liniile lor, cu numarul si valoarea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT x.WarehouseId, COUNT(DISTINCT x.OutboxId) AS Events, SUM(ISNULL(x.Amount, 0)) AS Amount
    FROM (
        SELECT o.Id AS OutboxId, m.WarehouseId, m.CostAmount AS Amount
        FROM core.Outbox AS o
        CROSS APPLY OPENJSON(o.Payload, '$.movements') WITH (WarehouseId int '$.warehouseId', CostAmount decimal(19,2) '$.costAmount') AS m
        WHERE o.CompanyId = @CompanyId AND o.ProcessedAt IS NULL AND o.EventType LIKE N'%.MiscareStocValidata'
        UNION ALL
        SELECT o.Id, a.WarehouseId, a.Amount
        FROM core.Outbox AS o
        CROSS APPLY OPENJSON(o.Payload, '$.lines') WITH (WarehouseId int '$.warehouseId', Amount decimal(19,2) '$.amount') AS a
        WHERE o.CompanyId = @CompanyId AND o.ProcessedAt IS NULL AND o.EventType LIKE N'%.CostStocAjustat'
    ) AS x
    WHERE x.WarehouseId IS NOT NULL
    GROUP BY x.WarehouseId;
END;
