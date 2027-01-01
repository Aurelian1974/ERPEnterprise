CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_RebateContext
    @CompanyId int,
    @Lines     nvarchar(max),
    @ExcludeId bigint = NULL
AS
BEGIN
    -- Datele dupa care se judeca si se contabilizeaza reducerea de pret pe liniile de factura date (02.04, A5 4.11; R212). @ExcludeId = nota judecata, ca liniile ei
    -- sa nu intre la reducerile de dinainte. Regulile sunt ale handlerului; procedura numai citeste, doar din firma data. La validare, documentele sunt deja blocate
    -- (purch.usp_PurchaseDocument_Lock).
    -- @Lines = JSON {InvoiceLineId, NetAmount, QtyBase}, cate un rand pe linie: ce se cere acum pe ea, reducerea fara TVA sau cantitatea creditata (0 = nimic).
    -- SP-07, exceptie: @Lines e JSON, ca la celelalte proceduri ale facturii (purch.usp_SupplierInvoice_Save); forma listelor structurate se hotaraste la R201.
    -- Primul set, cate un rand pe linie:
    --   NetAmount = valoarea liniei, QtyBase = cantitatea ei; CreditedQtyBase = cantitatea creditata deja, fara reducerile de pret: din factura (FS-FF) si din returul
    --     marfii, cand nota lui scade factura asta (FS-RT, dupa factura pastrata pe linia notei; nota validata inainte de R216 nu o are, deci se alege acum, dupa
    --     purch.fn_ReturnedGoodsInvoices). Cand factura are mai multe linii din aceeasi linie de NIR, cantitatea din retur se imparte intre ele, o singura data: fiecare
    --     linie ia cel mult cat are legat de NIR, intai ce ramane liber peste cerere, apoi din cantitatea ceruta, deci liniile unei note se judeca impreuna; ultima ia
    --     restul.
    --     RebateAmount = redus deja prin alte note validate, fara TVA, in moneda facturii;
    --   HasUndecidedDifference = 1 cat linia are o diferenta fata de NIR inca nedecisa;
    --   OpenPriceDiffRon = diferenta de pret fata de NIR ramasa pe 408 (nu a corectat costul marfii), minus partea acoperita de reducerile de dinainte. O corecteaza
    --     toleranta (Result 2) si acceptarea pretului (Result 4 cu Decision 1); in rest ramane.
    --   NonStockAssetKind = felul de imobilizare al liniei (reducerea ei scade 231, nu costul marfii; R214); FromReceipt = 1: linia vine din NIR.
    -- Al doilea set: randurile de urmarire ale marfii receptionate din fiecare linie, tintele corectiei de cost (CA): linia de NIR din care vine linia de factura si
    -- liniile de NIR facute din ea (factura sosita inaintea marfii), in ordinea in care s-a impartit si valoarea lor la intrare (linia de NIR, Seq).
    -- Cifrele: SupplierInvoice.[Status] 3, SupplierReturn.[Status] 3, GoodsReceipt.[Status] 3 = validat; DocKind 3 = nota de credit; IsInternalReversal 0 = nota primita
    -- de la furnizor; CreditReason 3 = reducere de pret; Result 2 = in toleranta, 3 = diferenta de cantitate, 4 = diferenta de pret; Decision 1 = acceptata;
    -- core.DocumentLink.State 2 = legatura activa; NonStockAssetKind 0 = linie obisnuita, 1 = mijloc fix, 2 = investitie in curs.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Asked 1 = linie ceruta, 0 = alta linie a facturii din aceeasi linie de NIR, citita numai pentru impartirea marfii returnate. CreditedQtyBase aici e numai din FS-FF;
    -- CoveredRon = cat din diferenta fata de NIR au acoperit reducerile de dinainte.
    DECLARE @Line TABLE (Id bigint NOT NULL PRIMARY KEY, Asked bit NOT NULL, AskedNet decimal(19,4) NOT NULL DEFAULT (0),
        AskedQty decimal(19,6) NOT NULL DEFAULT (0), CreditedQtyBase decimal(19,6) NOT NULL DEFAULT (0), RebateAmount decimal(19,4) NOT NULL DEFAULT (0),
        CoveredRon decimal(19,4) NOT NULL DEFAULT (0));
    INSERT INTO @Line (Id, Asked, AskedNet, AskedQty)
    SELECT l.Id, 1, j.NetAmount, j.QtyBase
    FROM OPENJSON(@Lines) WITH (InvoiceLineId bigint, NetAmount decimal(19,4), QtyBase decimal(19,6)) AS j
    JOIN purch.SupplierInvoiceLine AS l ON l.Id = j.InvoiceLineId
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId AND i.CompanyId = @CompanyId;

    -- Marfa fiecarei linii: linia de NIR din care vine ori liniile de NIR facute din ea.
    DECLARE @Goods TABLE (InvoiceLineId bigint NOT NULL, ReceiptLineId bigint NOT NULL, PRIMARY KEY (InvoiceLineId, ReceiptLineId));
    INSERT INTO @Goods (InvoiceLineId, ReceiptLineId)
    SELECT l.Id, l.SourceLineId
    FROM @Line AS j
    JOIN purch.SupplierInvoiceLine AS l ON l.Id = j.Id AND l.SourceDocumentType = 'Purchasing.GoodsReceipt'
    WHERE l.SourceLineId IS NOT NULL
    UNION
    SELECT j.Id, d.DestLineId
    FROM @Line AS j
    JOIN core.DocumentLink AS d ON d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceLineId = j.Id AND d.ConsumptionGroup = 'RECEIVE'
    WHERE d.CompanyId = @CompanyId AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.State = 2;

    -- Liniile notelor din retur (FS-RT) validate ale marfii, cu factura din care scad.
    DECLARE @ReturnNote TABLE (LineId bigint NOT NULL PRIMARY KEY, ReceiptLineId bigint NOT NULL, QtyBase decimal(19,6) NOT NULL, InvoiceId bigint NULL);
    INSERT INTO @ReturnNote (LineId, ReceiptLineId, QtyBase, InvoiceId)
    SELECT nl.Id, rl.SourceReceiptLineId, ABS(nl.QtyBase), nl.CreditedInvoiceId
    FROM (SELECT DISTINCT ReceiptLineId FROM @Goods) AS g
    JOIN purch.SupplierReturnLine AS rl ON rl.SourceReceiptLineId = g.ReceiptLineId
    JOIN purch.SupplierInvoiceLine AS nl ON nl.SourceDocumentType = 'Purchasing.SupplierReturn' AND nl.SourceLineId = rl.Id
    JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
    WHERE n.CompanyId = @CompanyId AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] = 3;

    DECLARE @Unknown purch.ReturnedGoodsList;
    INSERT INTO @Unknown (LineId, ReceiptLineId, Qty, KeptInvoiceId, KeptQty)
    SELECT LineId, ReceiptLineId, QtyBase, NULL, 0 FROM @ReturnNote WHERE InvoiceId IS NULL;
    UPDATE x SET InvoiceId = f.InvoiceId FROM @ReturnNote AS x JOIN purch.fn_ReturnedGoodsInvoices(@CompanyId, @Unknown) AS f ON f.LineId = x.LineId;

    -- Marfa returnata si creditata, pe linie de NIR si factura, si liniile facturii care o au legata (NIR -> factura sau factura -> NIR).
    DECLARE @Returned TABLE (ReceiptLineId bigint NOT NULL, InvoiceId bigint NOT NULL, Qty decimal(19,6) NOT NULL, PRIMARY KEY (ReceiptLineId, InvoiceId));
    INSERT INTO @Returned (ReceiptLineId, InvoiceId, Qty)
    SELECT ReceiptLineId, InvoiceId, SUM(QtyBase) FROM @ReturnNote WHERE InvoiceId IS NOT NULL GROUP BY ReceiptLineId, InvoiceId;
    DECLARE @Linked TABLE (ReceiptLineId bigint NOT NULL, InvoiceLineId bigint NOT NULL, Qty decimal(28,12) NOT NULL, PRIMARY KEY (ReceiptLineId, InvoiceLineId));
    INSERT INTO @Linked (ReceiptLineId, InvoiceLineId, Qty)
    SELECT x.ReceiptLineId, x.InvoiceLineId, SUM(x.Qty)
    FROM (SELECT r.ReceiptLineId, d.DestLineId AS InvoiceLineId, d.Qty
          FROM @Returned AS r
          JOIN core.DocumentLink AS d ON d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = r.ReceiptLineId AND d.ConsumptionGroup = 'INVOICE'
          WHERE d.CompanyId = @CompanyId AND d.DestDocumentType = 'Purchasing.SupplierInvoice' AND d.DestDocumentId = r.InvoiceId AND d.State = 2
          UNION ALL
          SELECT r.ReceiptLineId, d.SourceLineId, d.Qty
          FROM @Returned AS r
          JOIN purch.GoodsReceiptLine AS gl ON gl.Id = r.ReceiptLineId
          JOIN core.DocumentLink AS d ON d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.DestDocumentId = gl.ReceiptId AND d.DestLineId = gl.Id
          WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceDocumentId = r.InvoiceId AND d.ConsumptionGroup = 'RECEIVE'
            AND d.State = 2) AS x
    WHERE x.InvoiceLineId IS NOT NULL
    GROUP BY x.ReceiptLineId, x.InvoiceLineId;
    INSERT INTO @Line (Id, Asked)
    SELECT DISTINCT k.InvoiceLineId, 0 FROM @Linked AS k WHERE NOT EXISTS (SELECT 1 FROM @Line AS j WHERE j.Id = k.InvoiceLineId);

    UPDATE j
    SET CreditedQtyBase = x.CreditedQty, RebateAmount = x.RebateAmount, CoveredRon = x.CoveredRon
    FROM @Line AS j
    CROSS APPLY (SELECT ISNULL(SUM(CASE WHEN n.CreditReason = 3 THEN 0 ELSE ABS(nl.QtyBase) END), 0) AS CreditedQty,
                        ISNULL(SUM(CASE WHEN n.CreditReason = 3 THEN -nl.NetAmount ELSE 0 END), 0) AS RebateAmount,
                        ISNULL(SUM(CASE WHEN n.CreditReason = 3 THEN -nl.NetAmountRon + ISNULL(nl.CostAdjustmentRon, 0) ELSE 0 END), 0) AS CoveredRon
                 FROM purch.SupplierInvoiceLine AS nl
                 JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
                 WHERE nl.SourceDocumentType = 'Purchasing.SupplierInvoice' AND nl.SourceLineId = j.Id AND n.CompanyId = @CompanyId AND n.DocKind = 3
                   AND n.IsInternalReversal = 0 AND n.[Status] = 3 AND (@ExcludeId IS NULL OR n.Id <> @ExcludeId)) AS x;

    -- Impartirea marfii returnate: Step 1 = cantitatea ramasa libera peste cerere, 2 = cantitatea ceruta, 3 = restul legat de NIR; FromLast 1 = ultima linie, care ia tot
    -- ce a mai ramas. OpenQty = cantitatea inca necreditata si neredusa, FreeQty = ce ramane din ea peste cerere. Sumele devin cantitati cu 12 zecimale: cu 6, la un pret
    -- unitar mare, diferenta ar ajunge la bani cand handlerul le intoarce in lei.
    DECLARE @ReturnCredit TABLE (InvoiceLineId bigint NOT NULL PRIMARY KEY, Qty decimal(28,12) NOT NULL);
    WITH Share AS (
        SELECT k.ReceiptLineId, l.InvoiceId, k.InvoiceLineId, k.Qty,
               LEAST(k.Qty, GREATEST(0, CAST(l.QtyBase * v.OpenPart - j.CreditedQtyBase AS decimal(28,12)))) AS OpenQty,
               LEAST(k.Qty, GREATEST(0, CAST(l.QtyBase * v.FreePart - j.CreditedQtyBase - j.AskedQty AS decimal(28,12)))) AS FreeQty
        FROM @Linked AS k
        JOIN @Line AS j ON j.Id = k.InvoiceLineId
        JOIN purch.SupplierInvoiceLine AS l ON l.Id = k.InvoiceLineId
        CROSS APPLY (SELECT CAST(CASE WHEN l.NetAmount = 0 THEN 1 ELSE 1 - GREATEST(0, LEAST(1, j.RebateAmount / l.NetAmount)) END AS decimal(18,15)) AS OpenPart,
                            CAST(CASE WHEN l.NetAmount = 0 THEN 1 ELSE 1 - GREATEST(0, LEAST(1, (j.RebateAmount + j.AskedNet) / l.NetAmount)) END AS decimal(18,15)) AS FreePart) AS v),
    Slot AS (
        SELECT s.ReceiptLineId, s.InvoiceId, s.InvoiceLineId, v.Qty,
               ISNULL(SUM(v.Qty) OVER (PARTITION BY s.ReceiptLineId, s.InvoiceId ORDER BY v.Step, s.InvoiceLineId
                                       ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS QtyBefore,
               ROW_NUMBER() OVER (PARTITION BY s.ReceiptLineId, s.InvoiceId ORDER BY v.Step DESC, s.InvoiceLineId DESC) AS FromLast
        FROM Share AS s
        CROSS APPLY (VALUES (1, s.FreeQty), (2, s.OpenQty - s.FreeQty), (3, s.Qty - s.OpenQty)) AS v (Step, Qty))
    INSERT INTO @ReturnCredit (InvoiceLineId, Qty)
    SELECT t.InvoiceLineId, SUM(LEAST(GREATEST(r.Qty - t.QtyBefore, 0), CASE WHEN t.FromLast = 1 THEN r.Qty ELSE t.Qty END))
    FROM Slot AS t
    JOIN @Returned AS r ON r.ReceiptLineId = t.ReceiptLineId AND r.InvoiceId = t.InvoiceId
    GROUP BY t.InvoiceLineId;

    SELECT l.Id AS InvoiceLineId, l.InvoiceId, COALESCE(i.Number, i.SupplierDocNo) AS DocumentNumber, i.[Status] AS DocumentStatus, i.DocKind, l.LineNumber, l.LineKind,
           l.QtyBase, l.NetAmount,
           j.CreditedQtyBase + ISNULL(r.Qty, 0) AS CreditedQtyBase, j.RebateAmount,
           CAST(CASE WHEN m.Result IN (3, 4) AND m.Decision IS NULL THEN 1 ELSE 0 END AS bit) AS HasUndecidedDifference,
           CONVERT(decimal(19,4), CASE WHEN m.PriceDiffAmountRon IS NULL OR m.Result NOT IN (3, 4) OR (m.Result = 4 AND m.Decision = 1) THEN 0
                                       ELSE m.PriceDiffAmountRon END - j.CoveredRon) AS OpenPriceDiffRon,
           l.NonStockAssetKind, CAST(CASE WHEN l.SourceDocumentType = 'Purchasing.GoodsReceipt' THEN 1 ELSE 0 END AS bit) AS FromReceipt
    FROM @Line AS j
    JOIN purch.SupplierInvoiceLine AS l ON l.Id = j.Id
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId
    LEFT JOIN @ReturnCredit AS r ON r.InvoiceLineId = l.Id
    OUTER APPLY (SELECT TOP (1) x.Result, x.Decision, x.PriceDiffAmountRon FROM purch.SupplierInvoiceMatch AS x WHERE x.LineId = l.Id ORDER BY x.Id DESC) AS m
    WHERE j.Asked = 1;

    SELECT x.InvoiceLineId, t.Id AS TrackingId, t.QtyBase
    FROM @Goods AS x
    JOIN purch.GoodsReceiptLine AS gl ON gl.Id = x.ReceiptLineId
    JOIN purch.GoodsReceipt AS g ON g.Id = gl.ReceiptId AND g.CompanyId = @CompanyId AND g.[Status] = 3
    JOIN purch.GoodsReceiptLineTracking AS t ON t.LineId = gl.Id
    WHERE t.QtyBase > 0
    ORDER BY x.InvoiceLineId, t.LineId, t.Seq;
END;
