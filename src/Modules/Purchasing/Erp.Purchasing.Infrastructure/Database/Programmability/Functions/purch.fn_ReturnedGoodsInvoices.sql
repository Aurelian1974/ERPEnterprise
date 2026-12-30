CREATE OR ALTER FUNCTION purch.fn_ReturnedGoodsInvoices (@CompanyId int, @Lines purch.ReturnedGoodsList READONLY)
RETURNS @Choice TABLE (
    LineId        bigint        NOT NULL PRIMARY KEY,
    ReceiptLineId bigint        NOT NULL,
    Step          int           NOT NULL,
    Qty           decimal(19,6) NOT NULL,
    KeptInvoiceId bigint        NULL,
    KeptQty       decimal(19,6) NOT NULL,
    InvoiceId     bigint        NULL)
AS
BEGIN
    -- Factura din care scade fiecare linie de marfa returnata (02.04, A5 4.11; R160, R216), la validarea returului (marfa contata ca facturata) si a notei din retur
    -- (FS-RT): intai factura pastrata pe linia returului, cat mai are ce sa i se crediteze; altfel cea mai noua care mai are cel putin cantitatea liniei, dupa ce au
    -- rezervat celelalte retururi si note si liniile dinaintea ei; altfel cea pastrata; altfel cea la care a ramas cel mai mult. InvoiceId NULL = linia de NIR nu are
    -- nicio factura validata.
    INSERT INTO @Choice (LineId, ReceiptLineId, Step, Qty, KeptInvoiceId, KeptQty)
    SELECT l.LineId, l.ReceiptLineId, ROW_NUMBER() OVER (PARTITION BY l.ReceiptLineId ORDER BY l.LineId), l.Qty, l.KeptInvoiceId, l.KeptQty
    FROM @Lines AS l;

    -- SP-08, exceptie: liniile aceleiasi linii de NIR se iau pe rand (Step), fiindca fiecare alegere schimba ce a mai ramas pe facturi pentru urmatoarea; un pas ia
    -- deodata cate o linie din fiecare linie de NIR, deci pasii sunt cate linii de retur are cel mult o linie de NIR (de regula, loturile ei).
    DECLARE @Step int = 1, @LastStep int = (SELECT MAX(c.Step) FROM @Choice AS c);
    WHILE @Step <= @LastStep
    BEGIN
        UPDATE c
        SET InvoiceId = f.InvoiceId
        FROM @Choice AS c
        CROSS APPLY (SELECT TOP (1) q.InvoiceId
                     FROM (SELECT i.InvoiceId, i.Qty - i.ReservedQty - ISNULL(b.ReservedQty, 0) AS LeftQty,
                                  CASE WHEN i.InvoiceId = c.KeptInvoiceId AND i.Qty - i.CreditedQty - ISNULL(b.Qty, 0) > 0 THEN 0 ELSE 1 END AS NotKept
                           FROM purch.fn_ReceiptLineInvoices(@CompanyId, c.ReceiptLineId) AS i
                           -- Liniile dinainte din acelasi apel: din rezervare lipseste ce e deja rezervat de returul lor pe aceeasi factura.
                           OUTER APPLY (SELECT SUM(x.Qty) AS Qty, SUM(GREATEST(x.Qty - CASE WHEN x.KeptInvoiceId = x.InvoiceId THEN x.KeptQty ELSE 0 END, 0)) AS ReservedQty
                                        FROM @Choice AS x
                                        WHERE x.ReceiptLineId = c.ReceiptLineId AND x.InvoiceId = i.InvoiceId) AS b) AS q
                     ORDER BY q.NotKept, CASE WHEN q.LeftQty >= c.Qty THEN 0 ELSE 1 END,
                              CASE WHEN q.LeftQty < c.Qty AND q.InvoiceId = c.KeptInvoiceId THEN 0 ELSE 1 END,
                              CASE WHEN q.LeftQty >= c.Qty THEN 0 ELSE q.LeftQty END DESC, q.InvoiceId DESC) AS f
        WHERE c.Step = @Step;
        SET @Step += 1;
    END;
    RETURN;
END;
