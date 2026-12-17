CREATE OR ALTER PROCEDURE purch.usp_ImportReceipt_Costs
    @CompanyId int,
    @ReceiptId bigint
AS
BEGIN
    -- Componentele costului pe liniile unui NIR (02.04 A6 3.2; IImportCostReader, raportul „Structura costului de achizitie”).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.ReceiptLineId, c.Component, c.SourceType, c.SourceLineId, c.AmountRon
    FROM purch.GoodsReceiptLineCost AS c
    JOIN purch.GoodsReceiptLine AS l ON l.Id = c.ReceiptLineId
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId AND r.CompanyId = @CompanyId
    WHERE l.ReceiptId = @ReceiptId
    ORDER BY l.LineNumber, c.Component, c.Id;
END;
