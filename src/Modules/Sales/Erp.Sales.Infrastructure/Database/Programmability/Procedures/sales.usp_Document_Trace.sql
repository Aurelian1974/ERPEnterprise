CREATE OR ALTER PROCEDURE sales.usp_Document_Trace
    @CompanyId int,
    @Docs      nvarchar(max),
    @Today     date
AS
BEGIN
    -- Nodurile drumului documentului (02.03, V7 3.6): pentru fiecare document de vanzare dat (tip, id), numarul, data, starea, clientul, valoarea in lei, cine
    -- l-a validat si ce asteapta ramura: comanda nelivrata (NOT_DELIVERED), aviz nefacturat (NOT_INVOICED), retur fara decizie (RETURN_UNDECIDED), nota de
    -- credit in aprobare (CREDIT_APPROVAL), factura restanta (OVERDUE; sales.fn_OverdueInvoices). Legaturile vin din Nucleu (core.DocumentLink), citite de
    -- aplicatie. Documentele altor firme sau tipurile necunoscute nu apar.
    -- Starea se intoarce asa cum e in tabela:
    -- SalesQuote.Status: 1 ciorna, 2 spre aprobare, 4 inchisa, 5 aprobata, 6 trimisa, 7 acceptata, 9 anulata, 10 pierduta, 11 expirata.
    -- SalesOrder.Status: 1 ciorna, 2 spre aprobare, 3 confirmata, 4 inchisa, 9 anulata. SalesProforma.Status: 1 ciorna, 3 emisa, 4 incasata, 9 anulata.
    -- DeliveryOrder.Status: 1 ciorna, 3 eliberata, 4 inchisa, 5 in culegere, 6 culeasa, 9 anulata.
    -- SalesDeliveryNote.Status: 1 ciorna, 3 validat, 4 inchis, 6 plecat, 7 livrat, 8 stornat, 9 anulat.
    -- SalesInvoice.Status: 1 ciorna, 3 validata (inca neincasata integral), 4 incasata (nu e restanta), 8 stornata, 9 anulata; ApprovalStatus: 1 in asteptare.
    -- CustomerReturn.Status: 1 ciorna, 2 aprobat, 3 receptionat, 4 inchis, 5 verificat, 9 anulat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @D TABLE (DocType varchar(40) NOT NULL, DocId bigint NOT NULL, PRIMARY KEY (DocType, DocId));
    INSERT INTO @D SELECT DISTINCT DocType, DocId FROM OPENJSON(@Docs) WITH (DocType varchar(40), DocId bigint);

    -- Notele de credit nu au legatura in Nucleu: se ataseaza facturii pe care o corecteaza (linia cu OriginalInvoiceId) si returului din care vin. Al doilea
    -- set le leaga de parinte, factura inaintea returului.
    DECLARE @A TABLE (ParentType varchar(40) NOT NULL, ParentId bigint NOT NULL, DocId bigint NOT NULL, PRIMARY KEY (ParentType, ParentId, DocId));
    INSERT INTO @A
    SELECT DISTINCT 'Sales.Invoice', il.OriginalInvoiceId, c.Id
    FROM sales.SalesInvoiceLine AS il JOIN sales.SalesInvoice AS c ON c.Id = il.InvoiceId
    WHERE c.CompanyId = @CompanyId AND c.IsReversal = 1 AND c.[Status] <> 9
      AND il.OriginalInvoiceId IN (SELECT DocId FROM @D WHERE DocType IN ('Sales.Invoice', 'Sales.CreditNote'))
      AND NOT EXISTS (SELECT 1 FROM @D AS d WHERE d.DocId = c.Id AND d.DocType IN ('Sales.Invoice', 'Sales.CreditNote'));
    INSERT INTO @A
    SELECT 'Sales.CustomerReturn', c.CustomerReturnId, c.Id
    FROM sales.SalesInvoice AS c
    WHERE c.CompanyId = @CompanyId AND c.IsReversal = 1 AND c.[Status] <> 9
      AND c.CustomerReturnId IN (SELECT DocId FROM @D WHERE DocType = 'Sales.CustomerReturn')
      AND NOT EXISTS (SELECT 1 FROM @D AS d WHERE d.DocId = c.Id AND d.DocType IN ('Sales.Invoice', 'Sales.CreditNote'));
    INSERT INTO @D SELECT DISTINCT 'Sales.CreditNote', DocId FROM @A;

    SELECT d.DocType, d.DocId, x.Number, x.DocDate, x.[Status], x.PartnerName, x.ValueRon, x.ValidatedByName, x.Pending
    FROM @D AS d
    CROSS APPLY (
        SELECT q.Number, q.DocDate, q.[Status], p.Name AS PartnerName, CONVERT(decimal(19,4), q.NetAmountRon) AS ValueRon, u.DisplayName AS ValidatedByName,
               CAST(NULL AS varchar(20)) AS Pending
        FROM sales.SalesQuote AS q JOIN core.Partner AS p ON p.Id = q.PartnerId LEFT JOIN core.[User] AS u ON u.Id = q.SentBy
        WHERE d.DocType = 'Sales.Quote' AND q.Id = d.DocId AND q.CompanyId = @CompanyId
        UNION ALL
        SELECT o.Number, o.DocDate, o.[Status], p.Name, CONVERT(decimal(19,4), o.NetAmountRon), u.DisplayName,
               CASE WHEN o.[Status] = 3 AND EXISTS (SELECT 1 FROM sales.SalesOrderLine AS l
                         OUTER APPLY (SELECT SUM(CASE WHEN n.IsReversal = 1 THEN -dl.QtyBase ELSE dl.QtyBase END) AS Qty
                                      FROM sales.SalesDeliveryNoteLine AS dl JOIN sales.SalesDeliveryNote AS n ON n.Id = dl.DeliveryNoteId
                                      WHERE dl.SalesOrderLineId = l.Id AND n.[Status] IN (3, 4, 6, 7)) AS r
                         WHERE l.SalesOrderId = o.Id AND l.QtyBase > ISNULL(r.Qty, 0) + l.ClosedQtyBase) THEN 'NOT_DELIVERED' END
        FROM sales.SalesOrder AS o JOIN core.Partner AS p ON p.Id = o.PartnerId LEFT JOIN core.[User] AS u ON u.Id = o.ConfirmedBy
        WHERE d.DocType = 'Sales.Order' AND o.Id = d.DocId AND o.CompanyId = @CompanyId
        UNION ALL
        SELECT f.Number, f.DocDate, f.[Status], p.Name, CONVERT(decimal(19,4), f.TotalAmountRon), u.DisplayName, NULL
        FROM sales.SalesProforma AS f JOIN core.Partner AS p ON p.Id = f.PartnerId LEFT JOIN core.[User] AS u ON u.Id = f.IssuedBy
        WHERE d.DocType = 'Sales.Proforma' AND f.Id = d.DocId AND f.CompanyId = @CompanyId
        UNION ALL
        SELECT g.Number, g.DocDate, g.[Status], NULL, NULL, NULL, NULL
        FROM sales.DeliveryOrder AS g WHERE d.DocType = 'Sales.DeliveryOrder' AND g.Id = d.DocId AND g.CompanyId = @CompanyId
        UNION ALL
        SELECT n.Number, n.DocDate, n.[Status], p.Name, CONVERT(decimal(19,4), CASE WHEN n.IsReversal = 1 THEN -n.NetAmountRon ELSE n.NetAmountRon END), u.DisplayName,
               CASE WHEN n.[Status] IN (3, 6, 7) AND n.IsReversal = 0 AND n.IsInvoiceDelivery = 0 THEN 'NOT_INVOICED' END
        FROM sales.SalesDeliveryNote AS n JOIN core.Partner AS p ON p.Id = n.PartnerId LEFT JOIN core.[User] AS u ON u.Id = n.ValidatedBy
        WHERE d.DocType = 'Sales.DeliveryNote' AND n.Id = d.DocId AND n.CompanyId = @CompanyId
        UNION ALL
        SELECT i.Number, i.DocDate, i.[Status], p.Name, CONVERT(decimal(19,4), i.TotalAmountRon), u.DisplayName,
               CASE WHEN i.ApprovalStatus = 1 THEN 'CREDIT_APPROVAL'
                    WHEN EXISTS (SELECT 1 FROM sales.fn_OverdueInvoices(@CompanyId, @Today) AS v WHERE v.InvoiceId = i.Id) THEN 'OVERDUE' END
        FROM sales.SalesInvoice AS i JOIN core.Partner AS p ON p.Id = i.PartnerId LEFT JOIN core.[User] AS u ON u.Id = i.ValidatedBy
        WHERE d.DocType IN ('Sales.Invoice', 'Sales.CreditNote') AND i.Id = d.DocId AND i.CompanyId = @CompanyId
        UNION ALL
        SELECT r.Number, r.DocDate, r.[Status], p.Name, CONVERT(decimal(19,4), r.CostAmountRon), u.DisplayName,
               CASE WHEN r.[Status] = 3 THEN 'RETURN_UNDECIDED' END
        FROM sales.CustomerReturn AS r JOIN core.Partner AS p ON p.Id = r.PartnerId LEFT JOIN core.[User] AS u ON u.Id = r.ApprovedBy
        WHERE d.DocType = 'Sales.CustomerReturn' AND r.Id = d.DocId AND r.CompanyId = @CompanyId
    ) AS x;

    SELECT ParentType, ParentId, 'Sales.CreditNote' AS DocType, DocId FROM @A ORDER BY CASE ParentType WHEN 'Sales.Invoice' THEN 0 ELSE 1 END, ParentId, DocId;
END;
GO
