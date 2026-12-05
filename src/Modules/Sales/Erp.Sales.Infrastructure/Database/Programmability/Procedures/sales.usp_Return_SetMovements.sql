CREATE OR ALTER PROCEDURE sales.usp_Return_SetMovements
    @CompanyId int,
    @Id        bigint,
    @Movements nvarchar(max)
AS
BEGIN
    -- Miscarile de intrare ale returului (02.03, V6 3.2 pasul 2), dupa IStockLedger.PostAsync: miscarea si costul fiecarui lot, costul liniei si al
    -- returului. @Movements: JSON (LotRowId, MovementId, UnitCostRon). Intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE t SET StockMovementId = j.MovementId, UnitCostRon = j.UnitCostRon
    FROM sales.CustomerReturnLot AS t
    JOIN sales.CustomerReturnLine AS l ON l.Id = t.LineId
    JOIN sales.CustomerReturn AS r ON r.Id = l.ReturnId
    JOIN OPENJSON(@Movements) WITH (LotRowId bigint, MovementId bigint, UnitCostRon decimal(19,6)) AS j ON j.LotRowId = t.Id
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    UPDATE l SET CostAmountRon = x.Cost, UnitCostRon = CASE WHEN l.QtyReceived > 0 THEN ROUND(x.Cost / l.QtyReceived, 6) ELSE l.UnitCostRon END
    FROM sales.CustomerReturnLine AS l
    CROSS APPLY (SELECT CAST(ROUND(ISNULL(SUM(t.QtyBase * ISNULL(t.UnitCostRon, 0)), 0), 4) AS decimal(19,4)) AS Cost
                 FROM sales.CustomerReturnLot AS t WHERE t.LineId = l.Id) AS x
    WHERE l.ReturnId = @Id AND EXISTS (SELECT 1 FROM sales.CustomerReturn AS r WHERE r.Id = @Id AND r.CompanyId = @CompanyId);

    UPDATE sales.CustomerReturn
    SET CostAmountRon = ISNULL((SELECT SUM(CostAmountRon) FROM sales.CustomerReturnLine WHERE ReturnId = @Id), 0)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    SELECT RowVersion FROM sales.CustomerReturn WHERE Id = @Id AND CompanyId = @CompanyId;
END;
