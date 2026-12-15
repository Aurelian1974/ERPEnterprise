CREATE OR ALTER PROCEDURE sales.usp_Credit_PeriodBase
    @CompanyId    int,
    @PartnerId    int,
    @From         date,
    @To           date,
    @CurrencyCode char(3)
AS
BEGIN
    -- Baza unei reduceri pe valoare acordate pe o perioada (02.03, V6 3.5, 4.4): vanzarile nete ale clientului pe cote de TVA, din facturile validate cu
    -- data in perioada, in moneda data, cu notele de credit validate care le-au micsorat. Facturile de avans si regularizarile lor nu intra.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT l.VatRateId, l.VatPercent, l.VatCategoryCode, MAX(l.VatExemptionReasonId) AS VatExemptionReasonId, SUM(l.NetAmount) AS NetAmount
    FROM sales.SalesInvoice AS i
    JOIN sales.SalesInvoiceLine AS l ON l.InvoiceId = i.Id
    WHERE i.CompanyId = @CompanyId AND i.PartnerId = @PartnerId AND i.CurrencyCode = @CurrencyCode AND i.[Status] IN (3, 4)
      AND i.DocDate BETWEEN @From AND @To AND i.InvoiceKind <> 2 AND l.SourceKind <> 6
    GROUP BY l.VatRateId, l.VatPercent, l.VatCategoryCode
    HAVING SUM(l.NetAmount) > 0
    ORDER BY l.VatPercent DESC, l.VatCategoryCode;
END;
