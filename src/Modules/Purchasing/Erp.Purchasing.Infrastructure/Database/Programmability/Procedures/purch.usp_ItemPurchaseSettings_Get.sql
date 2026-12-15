CREATE OR ALTER PROCEDURE purch.usp_ItemPurchaseSettings_Get
    @ItemId int
AS
BEGIN
    -- Marcajul de achizitie al articolului (A5 regula 3, A6 4.3): daca articolul e stocabil (nu se poate marca) si felul liniei propus pe factura.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id AS ItemId, i.IsStockable, s.InvoiceLineKind, s.RowVersion
    FROM core.Item AS i
    LEFT JOIN purch.ItemPurchaseSettings AS s ON s.ItemId = i.Id
    WHERE i.Id = @ItemId;
END;
