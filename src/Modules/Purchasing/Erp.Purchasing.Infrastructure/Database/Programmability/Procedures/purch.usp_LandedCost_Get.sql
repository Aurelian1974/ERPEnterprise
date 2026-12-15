CREATE OR ALTER PROCEDURE purch.usp_LandedCost_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- CA-NIR cu tintele lui (02.04 A6 4.5).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, SourceDocumentId, AllocationDate, Basis, Component, AmountRon, [Status], StockAdjustmentId
    FROM purch.LandedCostAllocation WHERE Id = @Id AND CompanyId = @CompanyId;

    SELECT t.ReceiptLineId, l.ReceiptId, t.BasisValue, t.AmountRon
    FROM purch.LandedCostAllocationTarget AS t
    JOIN purch.GoodsReceiptLine AS l ON l.Id = t.ReceiptLineId
    JOIN purch.LandedCostAllocation AS a ON a.Id = t.AllocationId AND a.CompanyId = @CompanyId
    WHERE t.AllocationId = @Id
    ORDER BY l.ReceiptId, l.LineNumber;
END;
