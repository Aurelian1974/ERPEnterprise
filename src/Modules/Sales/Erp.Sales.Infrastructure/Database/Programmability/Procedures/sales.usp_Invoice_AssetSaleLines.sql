CREATE OR ALTER PROCEDURE sales.usp_Invoice_AssetSaleLines
    @CompanyId  int,
    @From       date,
    @To         date
AS
BEGIN
    -- Liniile FV-MF validate (in stare 3 Validat sau 4 Incasat, nu note de credit) cu data in interval (02.15 M5 3.2, concordanta ASSET_SALES din C3;
    -- pasul M5.3). Aplicatia compara fiecare linie cu legatura DISPOSE a iesirii IMF-VZ.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id AS InvoiceId, i.Number, i.DocDate, l.Id AS LineId, l.AssetId, l.AssetInventoryNumber AS InventoryNumber, l.NetAmountRon
    FROM sales.SalesInvoice AS i
    JOIN sales.SalesInvoiceLine AS l ON l.InvoiceId = i.Id
    WHERE i.CompanyId = @CompanyId AND i.DocDate BETWEEN @From AND @To AND i.[Status] IN (3, 4) AND i.IsReversal = 0 AND l.AssetId IS NOT NULL
    ORDER BY i.DocDate, i.Id, l.[LineNo];
END;
