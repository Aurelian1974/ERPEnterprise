CREATE OR ALTER PROCEDURE purch.usp_ExceptionLog_Repeated
    @CompanyId      int,
    @FromUtc        datetime2(3),
    @ToUtc          datetime2(3),
    @MinOccurrences int = 2
AS
BEGIN
    -- Raportul „Exceptii repetate” (02.04 A7 3.5): furnizorul, articolul (varianta liniei de comanda, NIR sau factura; fara linie = la nivel de document) si tipul
    -- exceptiei care apar de cel putin @MinOccurrences ori in perioada, cu numarul de luni (ora Romaniei) in care apar, valoarea si ultima aparitie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH x AS (
        SELECT e.PartnerId, e.ExceptionCode, e.AmountRon, e.OccurredAt,
               COALESCE(ol.ItemVariantId, gl.ItemVariantId, il.ItemVariantId) AS ItemVariantId,
               CONVERT(date, e.OccurredAt AT TIME ZONE 'UTC' AT TIME ZONE 'GTB Standard Time') AS LocalDay
        FROM purch.ExceptionLog AS e
        LEFT JOIN purch.PurchaseOrderLine AS ol ON e.DocType = 'Purchasing.PurchaseOrder' AND ol.Id = e.DocLineId
        LEFT JOIN purch.GoodsReceiptLine AS gl ON e.DocType = 'Purchasing.GoodsReceipt' AND gl.Id = e.DocLineId
        LEFT JOIN purch.SupplierInvoiceLine AS il ON e.DocType IN ('Purchasing.SupplierInvoice', 'Purchasing.SupplierCreditNote') AND il.Id = e.DocLineId
        WHERE e.CompanyId = @CompanyId AND e.OccurredAt >= @FromUtc AND e.OccurredAt < @ToUtc AND e.PartnerId IS NOT NULL
    )
    SELECT x.PartnerId, MAX(p.Name) AS PartnerName, x.ItemVariantId, MAX(v.Code + N' · ' + v.Name) AS VariantLabel, x.ExceptionCode, COUNT(*) AS Occurrences,
           COUNT(DISTINCT DATEFROMPARTS(YEAR(x.LocalDay), MONTH(x.LocalDay), 1)) AS Months, SUM(x.AmountRon) AS AmountRon, MAX(x.OccurredAt) AS LastAt
    FROM x
    JOIN core.Partner AS p ON p.Id = x.PartnerId
    LEFT JOIN core.ItemVariant AS v ON v.Id = x.ItemVariantId
    GROUP BY x.PartnerId, x.ItemVariantId, x.ExceptionCode
    HAVING COUNT(*) >= @MinOccurrences
    ORDER BY Months DESC, Occurrences DESC, MAX(x.OccurredAt) DESC;
END;
GO
