CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_List
    @CompanyId int,
    @Status    tinyint = NULL
AS
BEGIN
    -- Elementele inbox-ului e-Factura ale firmei (02.04, A5 4.1, a5-01), cele mai noi intai; fara stare, cele de lucru (1, 2, 3).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id, i.SpvIndexNo, i.InvoiceNo, i.IssueDate, i.SupplierFiscalCode, i.SupplierName, i.PartnerId, p.Name AS PartnerName, i.CurrencyCode, i.TotalAmount,
           i.InvoiceTypeCode, i.[Status], i.InvoiceId, f.Number AS InvoiceNumber, i.ReceivedAt
    FROM purch.EInvoiceInboxItem AS i
    LEFT JOIN core.Partner AS p ON p.Id = i.PartnerId
    LEFT JOIN purch.SupplierInvoice AS f ON f.Id = i.InvoiceId
    WHERE i.CompanyId = @CompanyId AND (@Status IS NULL AND i.[Status] IN (1, 2, 3) OR i.[Status] = @Status)
    ORDER BY i.ReceivedAt DESC, i.Id DESC;
END;
