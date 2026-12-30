CREATE OR ALTER PROCEDURE purch.usp_SupplierReturn_SetMovements
    @CompanyId int,
    @Id        bigint,
    @Rows      nvarchar(max)
AS
BEGIN
    -- Dupa IStockLedger.PostAsync (02.04, A4 4.11): miscarea si costul fiecarei linii ({LineId, StockMovementId, CostAmountRon, InvoicedQtyBase}), apoi costul total
    -- al returului. Un singur rand pe linie: linia iesita din mai multe loturi vine cu suma costurilor si cu prima ei miscare. InvoicedQtyBase = cat din linie s-a contat ca marfa deja facturata (R216; NULL la linia fara NIR si la stornare); factura acelei marfi se alege aici
    -- (purch.fn_ReturnedGoodsInvoices), cat NIR-ul e blocat de validare.
    -- SP-07, exceptie: @Rows a ramas JSON, cu coloana noua in randul lui; forma listelor structurate se hotaraste la R201.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Movement TABLE (LineId bigint NOT NULL PRIMARY KEY, StockMovementId bigint NULL, CostAmountRon decimal(19,4) NULL, InvoicedQtyBase decimal(19,6) NULL,
                             InvoiceId bigint NULL);
    INSERT INTO @Movement (LineId, StockMovementId, CostAmountRon, InvoicedQtyBase)
    SELECT x.LineId, x.StockMovementId, x.CostAmountRon, x.InvoicedQtyBase
    FROM OPENJSON(@Rows) WITH (LineId bigint, StockMovementId bigint, CostAmountRon decimal(19,4), InvoicedQtyBase decimal(19,6)) AS x;

    DECLARE @Goods purch.ReturnedGoodsList;
    INSERT INTO @Goods (LineId, ReceiptLineId, Qty, KeptQty)
    SELECT l.Id, l.SourceReceiptLineId, m.InvoicedQtyBase, 0
    FROM @Movement AS m
    JOIN purch.SupplierReturnLine AS l ON l.Id = m.LineId AND l.ReturnId = @Id
    WHERE m.InvoicedQtyBase > 0 AND l.SourceReceiptLineId IS NOT NULL;
    UPDATE m SET InvoiceId = f.InvoiceId FROM @Movement AS m JOIN purch.fn_ReturnedGoodsInvoices(@CompanyId, @Goods) AS f ON f.LineId = m.LineId;

    -- Liniile se cauta dupa cheie, ca scrierea sa nu astepte dupa liniile altor retururi.
    UPDATE l
    SET StockMovementId = m.StockMovementId, CostAmountRon = m.CostAmountRon,
        UnitCostRon = CASE WHEN l.QtyBase = 0 THEN l.UnitCostRon ELSE CONVERT(decimal(19,6), ROUND(m.CostAmountRon / l.QtyBase, 6)) END,
        InvoicedQtyBase = m.InvoicedQtyBase, InvoiceId = m.InvoiceId
    FROM @Movement AS m
    INNER LOOP JOIN purch.SupplierReturnLine AS l WITH (FORCESEEK (PK_SupplierReturnLine (Id))) ON l.Id = m.LineId
    WHERE l.ReturnId = @Id AND EXISTS (SELECT 1 FROM purch.SupplierReturn AS r WHERE r.Id = @Id AND r.CompanyId = @CompanyId);

    UPDATE purch.SupplierReturn
    SET CostAmountRon = ISNULL((SELECT SUM(CostAmountRon) FROM purch.SupplierReturnLine WHERE ReturnId = @Id), 0)
    WHERE Id = @Id AND CompanyId = @CompanyId;
END;
