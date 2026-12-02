CREATE OR ALTER PROCEDURE purch.usp_SupplierReturn_SetMovements
    @CompanyId int,
    @Id        bigint,
    @Rows      nvarchar(max)
AS
BEGIN
    -- Dupa IStockLedger.PostAsync (02.04, A4 4.11): miscarea si costul fiecarei linii ({LineId, StockMovementId, CostAmountRon}), apoi costul total al returului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE l
    SET StockMovementId = m.StockMovementId, CostAmountRon = m.CostAmountRon,
        UnitCostRon = CASE WHEN l.QtyBase = 0 THEN l.UnitCostRon ELSE CONVERT(decimal(19,6), ROUND(m.CostAmountRon / l.QtyBase, 6)) END
    FROM purch.SupplierReturnLine AS l
    JOIN purch.SupplierReturn AS r ON r.Id = l.ReturnId
    JOIN OPENJSON(@Rows) WITH (LineId bigint, StockMovementId bigint, CostAmountRon decimal(19,4)) AS m ON m.LineId = l.Id
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    UPDATE purch.SupplierReturn
    SET CostAmountRon = ISNULL((SELECT SUM(CostAmountRon) FROM purch.SupplierReturnLine WHERE ReturnId = @Id), 0)
    WHERE Id = @Id AND CompanyId = @CompanyId;
END;
