CREATE OR ALTER PROCEDURE purch.usp_ImportReceipt_SaveCosts
    @ReceiptId bigint,
    @Costs     nvarchar(max)
AS
BEGIN
    -- SP-25, exceptie: procedura interna: apelantul a filtrat documentul pe firma, in aceeasi tranzactie.
    -- Componentele costului NIR-ului de import (02.04 A6 3.2, 4.4): rescrise pe NIR, cu consumul liniilor de cost (DVI, facturi auxiliare). O linie de cost consumata
    -- de alt NIR sau de un CA e refuzata (53655). Costul unitar al liniilor = Σ componente / cantitatea acceptata; TVA-ul NIR-ului de import e 0 (e pe DVI).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @C TABLE (ReceiptLineId bigint, Component tinyint, SourceType varchar(30), SourceLineId bigint, AmountRon decimal(19,4), Basis tinyint,
        InvoiceValueRon decimal(19,4));
    INSERT INTO @C
    SELECT ReceiptLineId, Component, SourceType, SourceLineId, AmountRon, Basis, InvoiceValueRon
    FROM OPENJSON(@Costs) WITH (ReceiptLineId bigint, Component tinyint, SourceType varchar(30), SourceLineId bigint, AmountRon decimal(19,4), Basis tinyint,
        InvoiceValueRon decimal(19,4));

    IF EXISTS (SELECT 1 FROM @C AS c
               JOIN purch.LandedCostConsumption AS x WITH (UPDLOCK, HOLDLOCK) ON x.SourceType = c.SourceType AND x.SourceLineId = c.SourceLineId
               WHERE c.Component <> 1 AND (x.ReceiptId IS NULL OR x.ReceiptId <> @ReceiptId))
        THROW 53655, N'O linie de cost a fost deja repartizată pe alt NIR sau într-un CA.', 1;

    BEGIN TRANSACTION;

    DELETE c FROM purch.GoodsReceiptLineCost AS c JOIN purch.GoodsReceiptLine AS l ON l.Id = c.ReceiptLineId
    WHERE l.ReceiptId = @ReceiptId AND c.LandedCostId IS NULL;
    DELETE FROM purch.LandedCostConsumption WHERE ReceiptId = @ReceiptId;

    INSERT INTO purch.GoodsReceiptLineCost (ReceiptLineId, Component, SourceType, SourceLineId, AmountRon, AllocationBasis, InvoiceValueRon)
    SELECT ReceiptLineId, Component, SourceType, SourceLineId, AmountRon, Basis, InvoiceValueRon FROM @C;

    INSERT INTO purch.LandedCostConsumption (SourceType, SourceLineId, ReceiptId, Component, AmountRon)
    SELECT SourceType, SourceLineId, @ReceiptId, MIN(Component), SUM(AmountRon) FROM @C WHERE Component <> 1 GROUP BY SourceType, SourceLineId;

    UPDATE l SET UnitCostRon = CONVERT(decimal(19,6), t.Total / l.AcceptedQtyBase), VatAmountRon = 0
    FROM purch.GoodsReceiptLine AS l
    CROSS APPLY (SELECT SUM(c.AmountRon) AS Total FROM purch.GoodsReceiptLineCost AS c WHERE c.ReceiptLineId = l.Id) AS t
    WHERE l.ReceiptId = @ReceiptId AND l.AcceptedQtyBase > 0 AND t.Total IS NOT NULL;

    UPDATE r SET VatAmountRon = (SELECT SUM(VatAmountRon) FROM purch.GoodsReceiptLine WHERE ReceiptId = r.Id)
    FROM purch.GoodsReceipt AS r WHERE r.Id = @ReceiptId;

    COMMIT;
END;
