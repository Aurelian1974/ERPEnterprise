CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_SetMovements
    @CompanyId int,
    @Rows      nvarchar(max)
AS
BEGIN
    -- Completeaza randurile de urmarire cu rezultatul mutarii de stoc (02.04, A4 3.3, 4.6 pasul 3): @Rows = tablou JSON {TrackingId, StockMovementId, LotId, SerialId,
    -- CostAmountRon}; CostAmountRon = valoarea cu care a intrat marfa, la care iese returul (4.11, R313). Fara Stocuri licentiate, numai ea e completata.
    -- Doar randurile unui NIR din firma data; se apeleaza in tranzactia validarii.
    -- SP-07, exceptie: @Rows a ramas JSON, cu coloana noua in randul lui; forma listelor structurate se hotaraste la R201.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE t SET StockMovementId = x.StockMovementId, LotId = x.LotId, SerialId = x.SerialId, CostAmountRon = x.CostAmountRon
    FROM purch.GoodsReceiptLineTracking AS t
    JOIN OPENJSON(@Rows) WITH (TrackingId bigint '$.TrackingId', StockMovementId bigint '$.StockMovementId', LotId int '$.LotId', SerialId int '$.SerialId',
                                CostAmountRon decimal(19,4) '$.CostAmountRon') AS x
        ON x.TrackingId = t.Id
    WHERE EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS l JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId WHERE l.Id = t.LineId AND r.CompanyId = @CompanyId);
END;
