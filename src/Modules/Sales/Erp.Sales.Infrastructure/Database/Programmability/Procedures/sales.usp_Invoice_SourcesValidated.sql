CREATE OR ALTER PROCEDURE sales.usp_Invoice_SourcesValidated
    @CompanyId int,
    @InvoiceId bigint
AS
BEGIN
    -- Trasabilitatea facturii la validare (02.03, V5 3.2; hotarat la R148, 23.12.2026): 1 numai daca factura firmei are cel putin o linie si fiecare linie
    -- are ca sursa un document anterior validat, cu starea citita acum din tabelul sursei; altfel 0. Cu 1, factura se valideaza si pentru un client blocat.
    -- SourceKind al liniei: 1 linie de aviz · 2 linie de comanda · 4 linie de raport de consum (consignatie) · 6 regularizarea unei facturi de avans.
    -- Liniile 3 (plan de facturare) si 5 (manuala, fara sursa) nu au document anterior validat; 7-9 sunt ale notelor de credit, care nu trec pe aici.
    -- Starile sursei care conteaza ca „validat”:
    --   aviz (sales.SalesDeliveryNote.Status): 3 Validat · 6 Plecat · 7 Livrat; nu si 1 Ciorna, 4 Inchis, 8 Stornat, 9 Anulat. Avizul intern al facturii cu
    --     livrare (IsInvoiceDelivery = 1) nu e document anterior: livrarea lui e noua;
    --   comanda (sales.SalesOrder.Status): 3 Confirmata · 4 Inchisa; nu si 1 Ciorna, 2 De aprobat, 9 Anulata;
    --   raport de consum (sales.ConsignmentReport.Status): 3 Validat; nu si 1 Ciorna, 4 Facturat, 9 Anulat;
    --   factura de avans (sales.SalesInvoice, InvoiceKind = 2 avans, Status): 3 Validata · 4 Incasata integral; nu si 1 Ciorna, 8 Stornata, 9 Anulata.
    -- Fiecare sursa se verifica si ea pe firma (SP-25).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(CASE
        WHEN EXISTS (SELECT 1 FROM sales.SalesInvoice AS i JOIN sales.SalesInvoiceLine AS l ON l.InvoiceId = i.Id
                     WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId)
         AND NOT EXISTS (
            SELECT 1
            FROM sales.SalesInvoice AS i
            JOIN sales.SalesInvoiceLine AS l ON l.InvoiceId = i.Id
            WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId
              AND NOT (
                    (l.SourceKind = 1 AND EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLine AS dl JOIN sales.SalesDeliveryNote AS d ON d.Id = dl.DeliveryNoteId
                                                  WHERE dl.Id = l.DeliveryNoteLineId AND d.CompanyId = @CompanyId AND d.IsInvoiceDelivery = 0
                                                    AND d.[Status] IN (3, 6, 7)))
                 OR (l.SourceKind = 2 AND EXISTS (SELECT 1 FROM sales.SalesOrderLine AS ol JOIN sales.SalesOrder AS o ON o.Id = ol.SalesOrderId
                                                  WHERE ol.Id = l.SalesOrderLineId AND o.CompanyId = @CompanyId AND o.[Status] IN (3, 4)))
                 OR (l.SourceKind = 4 AND EXISTS (SELECT 1 FROM sales.ConsignmentReportLine AS rl JOIN sales.ConsignmentReport AS r ON r.Id = rl.ReportId
                                                  WHERE rl.Id = l.ConsignmentReportLineId AND r.CompanyId = @CompanyId AND r.[Status] = 3))
                 OR (l.SourceKind = 6 AND EXISTS (SELECT 1 FROM sales.SalesInvoice AS a
                                                  WHERE a.Id = l.AdvanceInvoiceId AND a.CompanyId = @CompanyId AND a.InvoiceKind = 2 AND a.[Status] IN (3, 4)))))
        THEN 1 ELSE 0 END AS bit);
END;
