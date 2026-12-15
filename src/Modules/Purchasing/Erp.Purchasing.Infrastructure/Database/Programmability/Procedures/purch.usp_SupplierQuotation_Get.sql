CREATE OR ALTER PROCEDURE purch.usp_SupplierQuotation_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Oferta furnizorului (02.04 A2 3.5): antetul si liniile, cu decizia atribuirii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT q.Id, q.Number, q.TransactionTypeId, q.SupplierReference, q.PartnerId, p.Name AS PartnerName, q.RfqId, r.Number AS RfqNumber, q.[Version], q.QuoteDate,
           q.ValidUntil, q.CurrencyCode, q.PaymentTermDays, q.LeadTimeDays, q.Incoterm, q.IncotermPlace, q.FreightAmount, q.MinOrderAmount, q.Notes, q.Source,
           q.ReplacedById, q.[Status], q.RowVersion
    FROM purch.SupplierQuotation AS q
    JOIN core.Partner AS p ON p.Id = q.PartnerId
    LEFT JOIN purch.Rfq AS r ON r.Id = q.RfqId
    WHERE q.Id = @Id AND q.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.RfqLineId, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.Description, l.UomId, m.Code AS UomCode, l.UomFactor, l.Qty,
           l.MinQty, l.UnitPrice, l.DiscountPct, l.LeadTimeDays, l.IsAlternative, l.Notes, l.Decision
    FROM purch.SupplierQuotationLine AS l
    JOIN purch.SupplierQuotation AS q ON q.Id = l.QuotationId AND q.CompanyId = @CompanyId
    JOIN core.UnitOfMeasure AS m ON m.Id = l.UomId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    WHERE l.QuotationId = @Id
    ORDER BY l.LineNumber;
END;
GO
