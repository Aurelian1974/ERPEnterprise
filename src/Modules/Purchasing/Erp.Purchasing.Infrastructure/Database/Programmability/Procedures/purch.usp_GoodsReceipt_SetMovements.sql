CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_SetMovements
    @CompanyId int,
    @Rows      nvarchar(max)
AS
BEGIN
    -- Completeaza randurile de urmarire cu rezultatul mutarii de stoc (02.04, A4 3.3, 4.6 pasul 3): @Rows = tablou JSON {TrackingId, StockMovementId, LotId, SerialId}.
    -- Doar randurile unui NIR din firma data; se apeleaza in tranzactia validarii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE t SET StockMovementId = x.StockMovementId, LotId = x.LotId, SerialId = x.SerialId
    FROM purch.GoodsReceiptLineTracking AS t
    JOIN OPENJSON(@Rows) WITH (TrackingId bigint '$.TrackingId', StockMovementId bigint '$.StockMovementId', LotId int '$.LotId', SerialId int '$.SerialId') AS x
        ON x.TrackingId = t.Id
    WHERE EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS l JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId WHERE l.Id = t.LineId AND r.CompanyId = @CompanyId);
END;
