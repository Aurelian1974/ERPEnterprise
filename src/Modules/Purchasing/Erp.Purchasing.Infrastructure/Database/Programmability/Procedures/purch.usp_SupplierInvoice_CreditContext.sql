CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_CreditContext
    @CompanyId      int,
    @InvoiceLineIds core.BigIdList READONLY,
    @ReturnLineIds  core.BigIdList READONLY,
    @ExcludeId      bigint = NULL
AS
BEGIN
    -- Cantitatile dupa care se judeca o nota de credit (02.04, A5 4.11; R210, livrarea 2), pe fiecare linie sursa a ei: @InvoiceLineIds = liniile de
    -- factura creditate (nota FS-FF), @ReturnLineIds = liniile de retur creditate (nota FS-RT); randul intors poarta tipul sursei. @ExcludeId = nota judecata, ca
    -- liniile ei sa nu intre la „creditat deja”. Regulile (motivul, limitele, refuzurile) sunt ale handlerului; procedura numai citeste, doar din firma data.
    -- Pe linia de factura: QtyBase = cantitatea facturata; ReceiptLineId = linia de NIR din care vine linia (NULL: linie fara NIR); LinkedQtyBase = cantitatea
    -- legata activ de NIR (cea receptionata si facturata de linie; restul pana la QtyBase e facturat in plus); CreditedQtyBase = creditat deja de alte note FS-FF
    -- validate; ReceiptVatAmountRon / ReceiptNetAmountRon = TVA-ul si valoarea NIR-ului purtate de linia facturii (trec cu minus pe nota „se refactureaza”);
    -- ReceivedAfterQtyBase = cantitatea liniei receptionata dupa factura (factura sosita inaintea marfii: legaturile factura -> NIR, grupul RECEIVE, in ciorna sau
    -- active); pe linia de retur e 0. Tot la factura sosita inaintea marfii (R218): ReceivedAfterVatAmountRon = TVA-ul liniilor de NIR validate facute din linie, pe care
    -- „se refactureaza” il pune pe 4428; LinkedQtyBase = cat din marfa lor (ce s-a receptionat peste linia facturii) e facturat separat din NIR; DraftReceiptDate,
    -- DraftReceiptBy = primul NIR in ciorna facut din linie, si cel fara nicio legatura (receptia oarba nenumarata); HasCustoms 1 = linia e pe o declaratie vamala.
    -- Marfa liniei = linia de NIR din care vine ori liniile de NIR facute din ea; pe marfa ei:
    -- ReturnedQtyBase = returnat, pe retururi validate; ReturnNumber = numarul primului retur validat; ReturnCreditedQtyBase = creditat deja prin alte note FS-RT.
    -- UnitPrice, DiscountPct = pretul si reducerea liniei sursa: linia notei le pastreaza pe cele ale facturii.
    -- NonStockAssetKind, CostCenterId, ProjectId = felul de imobilizare al liniei de factura, centrul de cost si proiectul ei (ale liniei, altfel ale facturii); VatRateId,
    -- VatPercent, VatOperationType, DeductiblePct = TVA-ul liniei. Nota pe linia de imobilizare le ia pe toate de pe ea, ca sa scada de pe 231 ce a pus factura (R214).
    -- Pe linia de retur: 0 si NULL.
    -- Nota de reducere de pret (R212) nu crediteaza cantitate, deci nu intra la CreditedQtyBase; valoarea ei e in RebateAmount: cat s-a redus deja din linia de
    -- factura prin alte note validate, fara TVA, in moneda facturii. Pe linia de retur e 0.
    -- Pe linia de retur: QtyBase = cantitatea returnata pe linie; ReceiptLineId = linia de NIR a returului; ReceivedQtyBase = receptionat pe linia de NIR;
    -- LinkedQtyBase = facturat, adica legaturile active dintre linia de NIR si facturi (NIR -> factura, grupul INVOICE, si factura -> NIR, grupul RECEIVE, la factura
    -- sosita inaintea marfii); ReturnedQtyBase = returnat din linia de NIR, pe retururi validate; CreditedQtyBase = creditat deja prin alte note FS-RT validate;
    -- CreditQuotaQtyBase = cat se poate credita cu totul prin FS-RT pe linia de NIR (purch.fn_ReturnCreditQuota; 0 pe linia de factura si la returul fara NIR);
    -- InvoiceLineId = linia de factura validata din care s-a facut linia de NIR (marfa facturata inainte; altfel NULL). Linia aceea de factura se intoarce si ea,
    -- chiar daca nu e ceruta: FS-FF si FS-RT pe aceeasi marfa se judeca impreuna, pe cantitatile ei.
    -- La validarea notei documentele sursa sunt deja blocate de purch.usp_PurchaseDocument_Lock, deci limitele nu se schimba pana la commit.
    -- Cifrele: [Status] 3 = document validat (factura, nota, retur); DocKind 3 = nota de credit; IsInternalReversal 0 = nota primita de la furnizor (nu stornarea
    -- interna); CreditReason 3 = reducere de pret; GoodsReceipt.[Status] 1 = ciorna, 2 = in numarare; core.DocumentLink.State 1 = legatura in ciorna, 2 = legatura
    -- activa; NonStockAssetKind 0 = linie obisnuita, 1 = mijloc fix, 2 = investitie in curs.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Source TABLE (SourceDocumentType varchar(40) NOT NULL, SourceLineId bigint NOT NULL, PRIMARY KEY (SourceDocumentType, SourceLineId));
    INSERT INTO @Source (SourceDocumentType, SourceLineId)
    SELECT DISTINCT 'Purchasing.SupplierInvoice', j.Id FROM @InvoiceLineIds AS j
    UNION ALL
    SELECT DISTINCT 'Purchasing.SupplierReturn', j.Id FROM @ReturnLineIds AS j;

    -- Liniile de factura validate din care s-a facut NIR-ul marfii returnate (factura stornata intre timp nu mai are ce credita).
    DECLARE @InvoicedBefore TABLE (ReturnLineId bigint NOT NULL PRIMARY KEY, InvoiceLineId bigint NOT NULL);
    INSERT INTO @InvoicedBefore (ReturnLineId, InvoiceLineId)
    SELECT rl.Id, MIN(d.SourceLineId)
    FROM (SELECT DISTINCT Id FROM @ReturnLineIds) AS j
    JOIN purch.SupplierReturnLine AS rl ON rl.Id = j.Id
    JOIN purch.SupplierReturn AS r ON r.Id = rl.ReturnId AND r.CompanyId = @CompanyId
    JOIN purch.GoodsReceiptLine AS gl ON gl.Id = rl.SourceReceiptLineId
    JOIN core.DocumentLink AS d ON d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.DestDocumentId = gl.ReceiptId AND d.DestLineId = gl.Id
    JOIN purch.SupplierInvoice AS i ON i.Id = d.SourceDocumentId AND i.CompanyId = @CompanyId AND i.[Status] = 3
    WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2 AND d.SourceLineId IS NOT NULL
    GROUP BY rl.Id;
    INSERT INTO @Source (SourceDocumentType, SourceLineId)
    SELECT DISTINCT 'Purchasing.SupplierInvoice', b.InvoiceLineId FROM @InvoicedBefore AS b
    WHERE NOT EXISTS (SELECT 1 FROM @Source AS s WHERE s.SourceDocumentType = 'Purchasing.SupplierInvoice' AND s.SourceLineId = b.InvoiceLineId);

    -- Marfa fiecarei linii de factura: linia de NIR din care vine ori liniile de NIR validate facute din ea.
    DECLARE @Goods TABLE (InvoiceLineId bigint NOT NULL, ReceiptLineId bigint NOT NULL, PRIMARY KEY (InvoiceLineId, ReceiptLineId));
    INSERT INTO @Goods (InvoiceLineId, ReceiptLineId)
    SELECT l.Id, l.SourceLineId
    FROM @Source AS s
    JOIN purch.SupplierInvoiceLine AS l ON s.SourceDocumentType = 'Purchasing.SupplierInvoice' AND l.Id = s.SourceLineId
    WHERE l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND l.SourceLineId IS NOT NULL
    UNION
    SELECT s.SourceLineId, d.DestLineId
    FROM @Source AS s
    JOIN core.DocumentLink AS d ON d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceLineId = s.SourceLineId
    WHERE s.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.CompanyId = @CompanyId AND d.ConsumptionGroup = 'RECEIVE'
      AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.State = 2 AND d.DestLineId IS NOT NULL;

    SELECT s.SourceDocumentType, s.SourceLineId, i.Id AS DocumentId, COALESCE(i.Number, i.SupplierDocNo) AS DocumentNumber, i.[Status] AS DocumentStatus, l.LineNumber,
           ABS(l.QtyBase) AS QtyBase,
           CASE WHEN l.SourceDocumentType = 'Purchasing.GoodsReceipt' THEN l.SourceLineId END AS ReceiptLineId,
           CAST(0 AS decimal(19,6)) AS ReceivedQtyBase,
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d
                   WHERE l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = l.SourceLineId
                     AND d.ConsumptionGroup = 'INVOICE' AND d.CompanyId = @CompanyId AND d.DestDocumentType = 'Purchasing.SupplierInvoice' AND d.DestDocumentId = i.Id
                     AND d.DestLineId = l.Id AND d.State = 2), 0)
           + ISNULL((SELECT SUM(d.Qty) FROM @Goods AS g
                     JOIN core.DocumentLink AS d ON d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = g.ReceiptLineId AND d.ConsumptionGroup = 'INVOICE'
                     WHERE g.InvoiceLineId = l.Id AND (l.SourceDocumentType IS NULL OR l.SourceDocumentType <> 'Purchasing.GoodsReceipt') AND d.CompanyId = @CompanyId
                       AND d.State IN (1, 2)), 0) AS LinkedQtyBase,
           ISNULL((SELECT SUM(ABS(nl.QtyBase)) FROM purch.SupplierInvoiceLine AS nl
                   JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
                   WHERE nl.SourceDocumentType = 'Purchasing.SupplierInvoice' AND nl.SourceLineId = l.Id AND n.CompanyId = @CompanyId AND n.DocKind = 3
                     AND n.IsInternalReversal = 0 AND n.[Status] = 3 AND ISNULL(n.CreditReason, 0) <> 3 AND (@ExcludeId IS NULL OR n.Id <> @ExcludeId)), 0)
               AS CreditedQtyBase,
           ISNULL((SELECT SUM(ABS(x.QtyBase)) FROM @Goods AS g
                   JOIN purch.SupplierReturnLine AS x ON x.SourceReceiptLineId = g.ReceiptLineId
                   JOIN purch.SupplierReturn AS xr ON xr.Id = x.ReturnId
                   WHERE g.InvoiceLineId = l.Id AND xr.CompanyId = @CompanyId AND xr.[Status] = 3), 0) AS ReturnedQtyBase,
           l.ReceiptVatAmountRon, l.ReceiptNetAmountRon,
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d
                   WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceLineId = l.Id
                     AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.ConsumptionGroup = 'RECEIVE' AND d.State IN (1, 2)), 0) AS ReceivedAfterQtyBase,
           l.UnitPrice, l.DiscountPct, CAST(NULL AS bigint) AS InvoiceLineId,
           ISNULL((SELECT SUM(ABS(nl.QtyBase)) FROM @Goods AS g
                   JOIN purch.SupplierReturnLine AS x ON x.SourceReceiptLineId = g.ReceiptLineId
                   JOIN purch.SupplierInvoiceLine AS nl ON nl.SourceDocumentType = 'Purchasing.SupplierReturn' AND nl.SourceLineId = x.Id
                   JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
                   WHERE g.InvoiceLineId = l.Id AND n.CompanyId = @CompanyId AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] = 3
                     AND (@ExcludeId IS NULL OR n.Id <> @ExcludeId)), 0) AS ReturnCreditedQtyBase,
           (SELECT TOP (1) xr.Number FROM @Goods AS g
            JOIN purch.SupplierReturnLine AS x ON x.SourceReceiptLineId = g.ReceiptLineId
            JOIN purch.SupplierReturn AS xr ON xr.Id = x.ReturnId
            WHERE g.InvoiceLineId = l.Id AND xr.CompanyId = @CompanyId AND xr.[Status] = 3 ORDER BY xr.Id) AS ReturnNumber,
           CAST(0 AS decimal(19,6)) AS CreditQuotaQtyBase,
           ISNULL((SELECT SUM(-nl.NetAmount) FROM purch.SupplierInvoiceLine AS nl
                   JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
                   WHERE nl.SourceDocumentType = 'Purchasing.SupplierInvoice' AND nl.SourceLineId = l.Id AND n.CompanyId = @CompanyId AND n.DocKind = 3
                     AND n.IsInternalReversal = 0 AND n.[Status] = 3 AND n.CreditReason = 3 AND (@ExcludeId IS NULL OR n.Id <> @ExcludeId)), 0) AS RebateAmount,
           l.NonStockAssetKind, COALESCE(l.ProjectId, i.ProjectId) AS ProjectId, COALESCE(l.CostCenterId, i.CostCenterId) AS CostCenterId, l.VatRateId,
           vr.[Percent] AS VatPercent, l.VatOperationType, l.DeductiblePct,
           ISNULL((SELECT SUM(gl.VatAmountRon) FROM @Goods AS g JOIN purch.GoodsReceiptLine AS gl ON gl.Id = g.ReceiptLineId
                   WHERE g.InvoiceLineId = l.Id AND (l.SourceDocumentType IS NULL OR l.SourceDocumentType <> 'Purchasing.GoodsReceipt')), 0) AS ReceivedAfterVatAmountRon,
           w.ReceiptDate AS DraftReceiptDate, w.CreatedByName AS DraftReceiptBy,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM core.DocumentLink AS d
                                  WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceLineId = l.Id
                                    AND d.ConsumptionGroup = 'CUSTOMS' AND d.State IN (1, 2)) THEN 1 ELSE 0 END AS bit) AS HasCustoms
    FROM @Source AS s
    JOIN purch.SupplierInvoiceLine AS l ON s.SourceDocumentType = 'Purchasing.SupplierInvoice' AND l.Id = s.SourceLineId
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId AND i.CompanyId = @CompanyId
    JOIN core.VatRate AS vr ON vr.Id = l.VatRateId
    OUTER APPLY (SELECT TOP (1) r.ReceiptDate, u.DisplayName AS CreatedByName
                 FROM purch.GoodsReceiptLineSource AS gs
                 JOIN purch.GoodsReceiptLine AS gl ON gl.Id = gs.LineId
                 JOIN purch.GoodsReceipt AS r ON r.Id = gl.ReceiptId AND r.CompanyId = @CompanyId AND r.[Status] IN (1, 2)
                 LEFT JOIN core.[User] AS u ON u.Id = r.CreatedBy
                 WHERE gs.SourceDocumentType = 'Purchasing.SupplierInvoice' AND gs.SourceLineId = l.Id
                 ORDER BY r.Id) AS w
    UNION ALL
    SELECT s.SourceDocumentType, s.SourceLineId, r.Id, r.Number, r.[Status], rl.LineNumber, ABS(rl.QtyBase), rl.SourceReceiptLineId,
           ISNULL(gl.AcceptedQtyBase, 0),
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d
                   WHERE d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = gl.Id AND d.ConsumptionGroup = 'INVOICE' AND d.CompanyId = @CompanyId
                     AND d.DestDocumentType = 'Purchasing.SupplierInvoice' AND d.State = 2), 0)
           + ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d
                     WHERE d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.DestDocumentId = gl.ReceiptId AND d.DestLineId = gl.Id AND d.CompanyId = @CompanyId
                       AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2), 0),
           ISNULL((SELECT SUM(ABS(nl.QtyBase)) FROM purch.SupplierReturnLine AS x
                   JOIN purch.SupplierInvoiceLine AS nl ON nl.SourceDocumentType = 'Purchasing.SupplierReturn' AND nl.SourceLineId = x.Id
                   JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
                   WHERE x.SourceReceiptLineId = gl.Id AND n.CompanyId = @CompanyId AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] = 3
                     AND (@ExcludeId IS NULL OR n.Id <> @ExcludeId)), 0),
           ISNULL((SELECT SUM(ABS(x.QtyBase)) FROM purch.SupplierReturnLine AS x
                   JOIN purch.SupplierReturn AS xr ON xr.Id = x.ReturnId
                   WHERE x.SourceReceiptLineId = gl.Id AND xr.CompanyId = @CompanyId AND xr.[Status] = 3), 0),
           CAST(0 AS decimal(19,4)), CAST(0 AS decimal(19,4)), CAST(0 AS decimal(19,6)), rl.UnitPrice, rl.DiscountPct, b.InvoiceLineId,
           CAST(0 AS decimal(19,6)), CAST(NULL AS nvarchar(30)),
           CAST(ISNULL((SELECT q.QuotaQty FROM purch.fn_ReturnCreditQuota(@CompanyId, gl.Id, NULL, NULL) AS q), 0) AS decimal(19,6)),
           CAST(0 AS decimal(19,4)), CAST(0 AS tinyint), CAST(NULL AS int), CAST(NULL AS int), 0, 0, NULL, 0,
           CAST(0 AS decimal(19,4)), CAST(NULL AS date), CAST(NULL AS nvarchar(200)), CAST(0 AS bit)
    FROM @Source AS s
    JOIN purch.SupplierReturnLine AS rl ON s.SourceDocumentType = 'Purchasing.SupplierReturn' AND rl.Id = s.SourceLineId
    JOIN purch.SupplierReturn AS r ON r.Id = rl.ReturnId AND r.CompanyId = @CompanyId
    LEFT JOIN purch.GoodsReceiptLine AS gl ON gl.Id = rl.SourceReceiptLineId
    LEFT JOIN @InvoicedBefore AS b ON b.ReturnLineId = rl.Id;
END;
