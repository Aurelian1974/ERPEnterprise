CREATE OR ALTER PROCEDURE purch.usp_ImportReceipt_Warehouses
    @CompanyId  int,
    @ReceiptIds core.BigIdList READONLY
AS
BEGIN
    -- Gestiunile NIR-urilor cerute, numai din firma data: aplicatia verifica dreptul pe fiecare (02.04 A4 8). Un NIR inexistent sau din alta firma lipseste.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id AS ReceiptId, r.WarehouseId
    FROM @ReceiptIds AS x
    JOIN purch.GoodsReceipt AS r ON r.Id = x.Id AND r.CompanyId = @CompanyId;
END;
