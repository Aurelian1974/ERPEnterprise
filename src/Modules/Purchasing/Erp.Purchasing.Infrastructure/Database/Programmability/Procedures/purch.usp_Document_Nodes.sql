CREATE OR ALTER PROCEDURE purch.usp_Document_Nodes
    @CompanyId int,
    @Docs      nvarchar(max)
AS
BEGIN
    -- Nodurile drumului documentului (02.04 A7 3.4): pentru fiecare document de achizitie dat (tip, id), numarul, data, starea, partenerul, valoarea in lei,
    -- cine l-a validat si ce asteapta (comanda nereceptionata, NIR nefacturat, diferenta nedecisa, nota de credit asteptata, plata blocata). NIR-ul e nefacturat cat are o
    -- linie nestornata cu mai mult acceptat decat facturat (purch.fn_ReceiptLineInvoicedQty). Documentele altor firme sau tipurile necunoscute nu apar.
    -- Cifrele (SP-29): PurchaseOrder.[Status] 3 = confirmata, 6 = trimisa; GoodsReceipt.[Status] si SupplierReturn.[Status] 3 = validat; core.DocumentLink.State 2 = legatura
    -- activa; SupplierInvoiceMatch.Result 3 = diferenta de cantitate, 4 = diferenta de pret, 5 = fara receptie; SupplierInvoiceMatch.Decision 2 = nota de credit ceruta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @D TABLE (DocType varchar(40) NOT NULL, DocId bigint NOT NULL, PRIMARY KEY (DocType, DocId));
    INSERT INTO @D SELECT DISTINCT DocType, DocId FROM OPENJSON(@Docs) WITH (DocType varchar(40), DocId bigint);

    SELECT d.DocType, d.DocId, x.Number, x.DocDate, x.[Status], x.PartnerName, x.ValueRon, x.ValidatedByName, x.Pending
    FROM @D AS d
    CROSS APPLY (
        SELECT o.Number, o.DocDate, o.[Status], p.Name AS PartnerName, CONVERT(decimal(19,4), o.NetAmountRon) AS ValueRon, u.DisplayName AS ValidatedByName,
               CASE WHEN o.[Status] IN (3, 6) AND EXISTS (SELECT 1 FROM purch.PurchaseOrderLine AS l
                         OUTER APPLY (SELECT SUM(k.Qty) AS Qty FROM core.DocumentLink AS k WHERE k.SourceDocumentType = 'Purchasing.PurchaseOrder' AND k.SourceLineId = l.Id
                                      AND k.ConsumptionGroup = 'RECEIVE' AND k.State = 2) AS r
                         WHERE l.OrderId = o.Id AND l.IsClosed = 0 AND ISNULL(r.Qty, 0) < l.QtyBase) THEN 'NOT_RECEIVED' END AS Pending
        FROM purch.PurchaseOrder AS o JOIN core.Partner AS p ON p.Id = o.PartnerId LEFT JOIN core.[User] AS u ON u.Id = o.SentBy
        WHERE d.DocType = 'Purchasing.PurchaseOrder' AND o.Id = d.DocId AND o.CompanyId = @CompanyId
        UNION ALL
        SELECT n.Number, n.SupplierDocDate, n.[Status], p.Name, NULL, NULL, NULL
        FROM purch.SupplierDeliveryNote AS n JOIN core.Partner AS p ON p.Id = n.PartnerId
        WHERE d.DocType = 'Purchasing.SupplierDeliveryNote' AND n.Id = d.DocId AND n.CompanyId = @CompanyId
        UNION ALL
        SELECT g.Number, g.ReceiptDate, g.[Status], p.Name, CONVERT(decimal(19,4), g.NetAmountRon), u.DisplayName,
               CASE WHEN g.[Status] = 3 AND g.IsReversal = 0 AND EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS l
                         CROSS APPLY purch.fn_ReceiptLineInvoicedQty(@CompanyId, l.Id) AS i
                         WHERE l.ReceiptId = g.Id AND l.AcceptedQtyBase > i.Qty
                           AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv WHERE rv.ReversalOfLineId = l.Id)) THEN 'NOT_INVOICED' END
        FROM purch.GoodsReceipt AS g JOIN core.Partner AS p ON p.Id = g.PartnerId LEFT JOIN core.[User] AS u ON u.Id = g.ValidatedBy
        WHERE d.DocType = 'Purchasing.GoodsReceipt' AND g.Id = d.DocId AND g.CompanyId = @CompanyId
        UNION ALL
        SELECT r.Number, r.ReturnDate, r.[Status], p.Name, CONVERT(decimal(19,4), r.NetAmountRon), u.DisplayName,
               CASE WHEN r.[Status] = 3 AND r.ExpectCreditNote = 1 AND NOT EXISTS (SELECT 1 FROM core.DocumentLink AS k WHERE k.SourceDocumentType = 'Purchasing.SupplierReturn'
                         AND k.SourceDocumentId = r.Id AND k.ConsumptionGroup = 'CREDIT' AND k.State = 2) THEN 'CREDIT_EXPECTED' END
        FROM purch.SupplierReturn AS r JOIN core.Partner AS p ON p.Id = r.PartnerId LEFT JOIN core.[User] AS u ON u.Id = r.ValidatedBy
        WHERE d.DocType = 'Purchasing.SupplierReturn' AND r.Id = d.DocId AND r.CompanyId = @CompanyId
        UNION ALL
        SELECT ISNULL(i.Number, i.SupplierDocNo), i.DocumentDate, i.[Status], p.Name, CONVERT(decimal(19,4), i.NetAmountRon), u.DisplayName,
               CASE WHEN EXISTS (SELECT 1 FROM purch.SupplierInvoiceMatch AS m JOIN purch.SupplierInvoiceLine AS il ON il.Id = m.LineId
                                 WHERE il.InvoiceId = i.Id AND m.Result IN (3, 4, 5) AND m.Decision IS NULL) THEN 'DIFFERENCE_UNDECIDED'
                    WHEN EXISTS (SELECT 1 FROM purch.SupplierInvoiceMatch AS m JOIN purch.SupplierInvoiceLine AS il ON il.Id = m.LineId
                                 WHERE il.InvoiceId = i.Id AND m.Decision = 2) THEN 'CREDIT_EXPECTED'
                    WHEN i.PaymentBlockReason IS NOT NULL THEN 'PAYMENT_BLOCKED' END
        FROM purch.SupplierInvoice AS i JOIN core.Partner AS p ON p.Id = i.PartnerId LEFT JOIN core.[User] AS u ON u.Id = i.ValidatedBy
        WHERE d.DocType IN ('Purchasing.SupplierInvoice', 'Purchasing.SupplierCreditNote') AND i.Id = d.DocId AND i.CompanyId = @CompanyId
        UNION ALL
        SELECT c.Number, c.DeclarationDate, c.[Status], p.Name, CONVERT(decimal(19,4), c.CustomsValueRon), u.DisplayName, NULL
        FROM purch.ImportCustomsDeclaration AS c JOIN core.Partner AS p ON p.Id = c.PartnerId LEFT JOIN core.[User] AS u ON u.Id = c.ValidatedBy
        WHERE d.DocType = 'Purchasing.ImportCustomsDeclaration' AND c.Id = d.DocId AND c.CompanyId = @CompanyId
        UNION ALL
        SELECT CONCAT(N'CA ', a.Id), a.AllocationDate, a.[Status], NULL, CONVERT(decimal(19,4), a.AmountRon), u.DisplayName, NULL
        FROM purch.LandedCostAllocation AS a LEFT JOIN core.[User] AS u ON u.Id = a.ValidatedBy
        WHERE d.DocType = 'Purchasing.LandedCostAllocation' AND a.Id = d.DocId AND a.CompanyId = @CompanyId
        UNION ALL
        SELECT q.Number, q.DocDate, q.[Status], NULL, q.EstimatedValueRon, NULL, NULL
        FROM purch.PurchaseRequest AS q WHERE d.DocType = 'Purchasing.PurchaseRequest' AND q.Id = d.DocId AND q.CompanyId = @CompanyId
        UNION ALL
        SELECT n.Number, n.DocDate, n.[Status], NULL, NULL, NULL, NULL
        FROM purch.PurchaseNeed AS n WHERE d.DocType = 'Purchasing.PurchaseNeed' AND n.Id = d.DocId AND n.CompanyId = @CompanyId
        UNION ALL
        SELECT r.Number, r.DocDate, r.[Status], NULL, r.EstimatedValueRon, NULL, NULL
        FROM purch.Rfq AS r WHERE d.DocType = 'Purchasing.RequestForQuotation' AND r.Id = d.DocId AND r.CompanyId = @CompanyId
        UNION ALL
        SELECT q.Number, q.QuoteDate, q.[Status], p.Name, NULL, NULL, NULL
        FROM purch.SupplierQuotation AS q JOIN core.Partner AS p ON p.Id = q.PartnerId
        WHERE d.DocType = 'Purchasing.SupplierQuotation' AND q.Id = d.DocId AND q.CompanyId = @CompanyId
    ) AS x;

    -- Documentele atasate (fara legatura in Nucleu): PV-ul de diferente al NIR-ului si corectiile de cost (CA) ale diferentelor de pret acceptate pe factura.
    SELECT 'Purchasing.GoodsReceipt' AS ParentType, r.ReceiptId AS ParentId, 'Purchasing.ReceiptReport' AS DocType, r.Id AS DocId, r.Number, r.ReportDate AS DocDate
    FROM purch.ReceiptReport AS r JOIN @D AS d ON d.DocType = 'Purchasing.GoodsReceipt' AND d.DocId = r.ReceiptId
    WHERE r.CompanyId = @CompanyId
    UNION ALL
    SELECT d.DocType, il.InvoiceId, 'Inventory.LandedCost', m.LandedCostId, CONCAT(N'CA ', m.LandedCostId), CAST(m.DecidedAt AS date)
    FROM purch.SupplierInvoiceMatch AS m JOIN purch.SupplierInvoiceLine AS il ON il.Id = m.LineId
    JOIN @D AS d ON d.DocType = 'Purchasing.SupplierInvoice' AND d.DocId = il.InvoiceId
    WHERE m.LandedCostId IS NOT NULL;
END;
GO
