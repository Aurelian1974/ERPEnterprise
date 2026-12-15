CREATE OR ALTER PROCEDURE sales.usp_Invoice_Summary
    @Id bigint
AS
BEGIN
    -- SP-25, exceptie: cautare dupa Id pentru alte module sau pasi interni: intoarce firma randului, pe care o compara apelantul.
    -- Factura emisa pentru celelalte module (V5 6, ISalesInvoiceQueries): antetul, fara linii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT Id, CompanyId, Number, DocDate, InvoiceKind AS Kind, PartnerId, CurrencyCode, TotalAmount, AmountDue, TotalAmountRon, DueDate, [Status],
           EInvoiceStatus
    FROM sales.SalesInvoice WHERE Id = @Id;
END;
