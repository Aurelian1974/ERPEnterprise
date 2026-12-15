CREATE OR ALTER PROCEDURE fin.usp_ExpenseReport_SupplierPartners
    @CompanyId   int,
    @InvoiceIds  nvarchar(max)
AS
BEGIN
    -- Furnizorul fiecarei facturi din Achizitii indicate pe liniile unui decont (F1 4.4, C2 nota C2.2): partenerul partidei facturii, pentru nota
    -- 401 = 542 pe furnizor. Factura fara partida (inca nepreluata de F3) nu apare in rezultat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT DISTINCT CAST(o.SourceDocumentId AS int) AS InvoiceId, o.PartnerId
    FROM fin.OpenItem AS o
    WHERE o.CompanyId = @CompanyId AND o.SourceDocumentType = 'Purchasing.SupplierInvoice' AND o.Role = 2
      AND o.SourceDocumentId IN (SELECT CAST(j.value AS bigint) FROM OPENJSON(@InvoiceIds) AS j);
END;
