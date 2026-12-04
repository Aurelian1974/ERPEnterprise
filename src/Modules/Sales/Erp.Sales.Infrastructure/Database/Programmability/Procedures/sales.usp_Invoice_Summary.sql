CREATE OR ALTER PROCEDURE sales.usp_Invoice_Summary
    @Id bigint
AS
BEGIN
    -- Factura emisa pentru celelalte module (V5 6, ISalesInvoiceQueries): antetul, fara linii.
    SET NOCOUNT ON;
    SELECT Id, CompanyId, Number, DocDate, InvoiceKind AS Kind, PartnerId, CurrencyCode, TotalAmount, AmountDue, TotalAmountRon, DueDate, [Status],
           EInvoiceStatus
    FROM sales.SalesInvoice WHERE Id = @Id;
END;
