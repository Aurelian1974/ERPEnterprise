CREATE OR ALTER PROCEDURE sales.usp_Invoice_OpenAdvances
    @CompanyId        int,
    @PartnerId        int,
    @ExcludeInvoiceId bigint = NULL
AS
BEGIN
    -- Avansurile facturate si neregularizate ale clientului, pe cota de TVA (02.03, V5 3.3, usp_Advance_OpenBalances): baza si TVA-ul facturii de avans validate
    -- pe cota, regularizarile altor facturi (ciorne si validate, fara factura data) si restul; cota si UM-ul primei linii de avans pe cota, pentru linia de
    -- regularizare. Cele mai vechi primele.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT a.Id AS AdvanceInvoiceId, a.Number, a.DocDate, a.PartnerId, a.AdvanceOrderId AS SalesOrderId, o.Number AS SalesOrderNumber, a.CurrencyCode,
           k.VatRateId, k.VatCategoryCode, k.VatPercent, k.UomId, k.Base, k.Vat, ISNULL(s.Settled, 0) AS SettledBase, k.Base - ISNULL(s.Settled, 0) AS OpenBase
    FROM sales.SalesInvoice AS a
    LEFT JOIN sales.SalesOrder AS o ON o.Id = a.AdvanceOrderId
    CROSS APPLY (SELECT l.VatCategoryCode, l.VatPercent, MIN(l.VatRateId) AS VatRateId, MIN(l.UomId) AS UomId, SUM(l.NetAmount) AS Base,
                        SUM(l.VatAmount) AS Vat
                 FROM sales.SalesInvoiceLine AS l WHERE l.InvoiceId = a.Id GROUP BY l.VatCategoryCode, l.VatPercent) AS k
    OUTER APPLY (SELECT -SUM(sl.NetAmount) AS Settled FROM sales.SalesInvoiceLine AS sl
                 WHERE sl.AdvanceInvoiceId = a.Id AND sl.VatCategoryCode = k.VatCategoryCode AND sl.VatPercent = k.VatPercent
                   AND (@ExcludeInvoiceId IS NULL OR sl.InvoiceId <> @ExcludeInvoiceId)) AS s
    WHERE a.CompanyId = @CompanyId AND a.PartnerId = @PartnerId AND a.InvoiceKind = 2 AND a.[Status] IN (3, 4)
      AND k.Base - ISNULL(s.Settled, 0) > 0
    ORDER BY a.DocDate, a.Id, k.VatPercent DESC;
END;
