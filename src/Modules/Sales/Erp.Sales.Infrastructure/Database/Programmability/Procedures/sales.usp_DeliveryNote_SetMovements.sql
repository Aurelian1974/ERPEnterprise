CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_SetMovements
    @CompanyId int,
    @Id        bigint,
    @Movements nvarchar(max)
AS
BEGIN
    -- Miscarile de stoc ale avizului sau ale stornarii lui (02.03, V4 3.3 pasul 5; S3): pe fiecare rand de lot, miscarea si costul; linia si antetul
    -- primesc costul insumat (costul unitar = cost / cantitate). Intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    UPDATE t SET StockMovementId = m.MovementId, CostAmountRon = m.CostAmountRon,
        UnitCostRon = CASE WHEN t.QtyBase > 0 THEN CAST(m.CostAmountRon / t.QtyBase AS decimal(19,6)) END
    FROM sales.SalesDeliveryNoteLot AS t
    JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = t.LineId
    JOIN sales.SalesDeliveryNote AS d ON d.Id = l.DeliveryNoteId
    JOIN OPENJSON(@Movements) WITH (LotRowId bigint, MovementId bigint, CostAmountRon decimal(19,4)) AS m ON m.LotRowId = t.Id
    WHERE d.Id = @Id AND d.CompanyId = @CompanyId;

    UPDATE l SET CostAmountRon = c.Cost, UnitCostRon = CAST(c.Cost / l.QtyBase AS decimal(19,6))
    FROM sales.SalesDeliveryNoteLine AS l
    CROSS APPLY (SELECT SUM(ISNULL(t.CostAmountRon, 0)) AS Cost FROM sales.SalesDeliveryNoteLot AS t WHERE t.LineId = l.Id) AS c
    WHERE l.DeliveryNoteId = @Id;

    UPDATE sales.SalesDeliveryNote
    SET CostAmountRon = ISNULL((SELECT SUM(ISNULL(CostAmountRon, 0)) FROM sales.SalesDeliveryNoteLine WHERE DeliveryNoteId = @Id), 0)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    COMMIT;
    SELECT RowVersion FROM sales.SalesDeliveryNote WHERE Id = @Id;
END;
