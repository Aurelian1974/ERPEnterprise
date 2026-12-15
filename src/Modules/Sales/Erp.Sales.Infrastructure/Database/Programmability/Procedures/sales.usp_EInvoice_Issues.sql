CREATE OR ALTER PROCEDURE sales.usp_EInvoice_Issues
    @CompanyId   int,
    @AlertBefore date
AS
BEGIN
    -- Facturile cu probleme e-Factura (02.03, V5 3.7, „De rezolvat”): respinse, cu eroare de transmitere, intarziate, sau netrimise cu termenul pana la ziua
    -- data (o zi lucratoare inainte de termen); cu ultimul mesaj al ultimei incarcari.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT i.Id AS InvoiceId, i.Number, i.DocDate, i.PartnerId, p.Name AS PartnerName, i.EInvoiceStatus AS [Status], i.EInvoiceDeadline AS Deadline,
           (SELECT TOP (1) s.Messages FROM sales.EInvoiceSubmission AS s WHERE s.InvoiceId = i.Id ORDER BY s.Attempt DESC) AS LastMessage
    FROM sales.SalesInvoice AS i
    JOIN core.Partner AS p ON p.Id = i.PartnerId
    WHERE i.CompanyId = @CompanyId AND i.Number IS NOT NULL
      AND (i.EInvoiceStatus IN (4, 5, 6) OR (i.EInvoiceStatus = 1 AND i.EInvoiceDeadline <= @AlertBefore))
    ORDER BY i.EInvoiceDeadline, i.Id;
END;
