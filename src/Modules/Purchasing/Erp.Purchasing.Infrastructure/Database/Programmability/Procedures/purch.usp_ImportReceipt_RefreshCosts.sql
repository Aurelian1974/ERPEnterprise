CREATE OR ALTER PROCEDURE purch.usp_ImportReceipt_RefreshCosts
    @ReceiptId bigint
AS
BEGIN
    -- SP-25, exceptie: procedura interna: apelantul a filtrat documentul pe firma, in aceeasi tranzactie.
    -- La validarea NIR-ului (02.04 A6 4.4 pasii 4–5): costul unitar refacut din componente (cantitatea acceptata poate fi schimbata dupa aplicarea costurilor),
    -- diferenta de curs (marfa la cursul NIR-ului − valoarea facturii in lei) si starea DVI-urilor folosite.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Has bit = CASE WHEN EXISTS (SELECT 1 FROM purch.GoodsReceiptLineCost AS c JOIN purch.GoodsReceiptLine AS l ON l.Id = c.ReceiptLineId
                                         WHERE l.ReceiptId = @ReceiptId) THEN 1 ELSE 0 END;
    IF @Has = 1
        UPDATE l SET UnitCostRon = CONVERT(decimal(19,6), t.Total / l.AcceptedQtyBase), VatAmountRon = 0
        FROM purch.GoodsReceiptLine AS l
        CROSS APPLY (SELECT SUM(c.AmountRon) AS Total FROM purch.GoodsReceiptLineCost AS c WHERE c.ReceiptLineId = l.Id) AS t
        WHERE l.ReceiptId = @ReceiptId AND l.AcceptedQtyBase > 0 AND t.Total IS NOT NULL;

    SELECT @Has AS HasCosts,
           ISNULL((SELECT SUM(c.AmountRon - c.InvoiceValueRon) FROM purch.GoodsReceiptLineCost AS c JOIN purch.GoodsReceiptLine AS l ON l.Id = c.ReceiptLineId
                   WHERE l.ReceiptId = @ReceiptId AND c.Component = 1 AND c.InvoiceValueRon IS NOT NULL), 0) AS FxDifferenceRon;

    SELECT DISTINCT d.[Status]
    FROM purch.GoodsReceiptLineCost AS c
    JOIN purch.GoodsReceiptLine AS l ON l.Id = c.ReceiptLineId
    JOIN purch.ImportCustomsDeclarationLine AS dl ON dl.Id = c.SourceLineId AND c.SourceType = 'CustomsDeclarationLine'
    JOIN purch.ImportCustomsDeclaration AS d ON d.Id = dl.DeclarationId
    WHERE l.ReceiptId = @ReceiptId;
END;
