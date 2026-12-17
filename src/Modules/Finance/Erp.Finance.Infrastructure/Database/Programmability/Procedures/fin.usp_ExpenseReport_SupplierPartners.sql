CREATE OR ALTER PROCEDURE fin.usp_ExpenseReport_SupplierPartners
    @CompanyId   int,
    @InvoiceIds  nvarchar(max)
AS
BEGIN
    -- Furnizorul fiecarei facturi din Achizitii indicate pe liniile unui decont (F1 4.4, C2 nota C2.2): partenerul partidei facturii, pentru nota
    -- 401 = 542 pe furnizor, cu numarul si restul de plata (pozitiv). Factura fara partida (nevalidata sau inca nepreluata de F3) nu apare in
    -- rezultat: validarea decontului o refuza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT CAST(o.SourceDocumentId AS int) AS InvoiceId, o.PartnerId, o.DocumentNo, -o.OpenAmount AS OpenAmount
    FROM fin.OpenItem AS o
    WHERE o.CompanyId = @CompanyId AND o.SourceDocumentType = 'Purchasing.SupplierInvoice' AND o.SourceLineKey = N'' AND o.Role = 2
      AND o.SourceDocumentId IN (SELECT CAST(j.value AS bigint) FROM OPENJSON(@InvoiceIds) AS j);
END;
