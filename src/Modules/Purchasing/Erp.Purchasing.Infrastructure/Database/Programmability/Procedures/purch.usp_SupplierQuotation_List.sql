CREATE OR ALTER PROCEDURE purch.usp_SupplierQuotation_List
    @CompanyId int,
    @RfqId     bigint = NULL,
    @PartnerId int = NULL
AS
BEGIN
    -- Lista ofertelor (02.04 A2 11), cu valoarea neta in moneda ofertei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) q.Id, q.Number, q.SupplierReference, q.PartnerId, p.Name AS PartnerName, q.RfqId, r.Number AS RfqNumber, q.[Version], q.QuoteDate, q.ValidUntil,
           q.CurrencyCode, q.[Status],
           CONVERT(decimal(19,4), ISNULL((SELECT SUM(l.Qty * l.UnitPrice * (1 - l.DiscountPct / 100)) FROM purch.SupplierQuotationLine AS l
                                          WHERE l.QuotationId = q.Id AND l.IsAlternative = 0), 0)) AS NetAmount
    FROM purch.SupplierQuotation AS q
    JOIN core.Partner AS p ON p.Id = q.PartnerId
    LEFT JOIN purch.Rfq AS r ON r.Id = q.RfqId
    WHERE q.CompanyId = @CompanyId AND (@RfqId IS NULL OR q.RfqId = @RfqId) AND (@PartnerId IS NULL OR q.PartnerId = @PartnerId)
    ORDER BY q.Id DESC;
END;
GO
