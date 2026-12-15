CREATE OR ALTER PROCEDURE purch.usp_QuotationComparison_Get
    @CompanyId int,
    @RfqId     bigint
AS
BEGIN
    -- Datele compararii ofertelor (02.04 A2 4.5): cererea, liniile ei (cu necesarul de origine si furnizorul actual = preferatul variantei din catalog), ofertele
    -- active (inregistrate, acceptate, respinse) cu ratingul manual al furnizorului, liniile lor si atribuirea salvata. Pretul comparabil se calculeaza in C# (SP-13).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id AS RfqId, Number, [Status], EstimatedValueRon, DeliveryWarehouseId, DeliveryDate
    FROM purch.Rfq WHERE Id = @RfqId AND CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.ItemVariantId, COALESCE(v.Name, l.Description) AS Label, l.Qty, l.UomFactor, l.NeedLineId, nl.NeedId, nl.WarehouseId AS NeedWarehouseId,
           inc.PartnerId AS IncumbentPartnerId
    FROM purch.RfqLine AS l
    JOIN purch.Rfq AS r ON r.Id = l.RfqId AND r.CompanyId = @CompanyId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN purch.PurchaseNeedLine AS nl ON nl.Id = l.NeedLineId
    OUTER APPLY (SELECT TOP (1) si.PartnerId FROM purch.SupplierItem AS si
                 WHERE si.CompanyId = @CompanyId AND si.ItemVariantId = l.ItemVariantId AND si.IsPreferred = 1 AND si.IsActive = 1 ORDER BY si.Id) AS inc
    WHERE l.RfqId = @RfqId
    ORDER BY l.LineNumber;

    SELECT q.Id, q.Number, q.SupplierReference, q.PartnerId, p.Name AS PartnerName, q.CurrencyCode, q.FreightAmount, q.MinOrderAmount, q.LeadTimeDays, q.PaymentTermDays,
           q.Incoterm, q.IncotermPlace, q.ValidUntil, q.[Status], t.Rating
    FROM purch.SupplierQuotation AS q
    JOIN core.Partner AS p ON p.Id = q.PartnerId
    LEFT JOIN purch.SupplierTerms AS t ON t.CompanyId = q.CompanyId AND t.PartnerId = q.PartnerId
    WHERE q.RfqId = @RfqId AND q.CompanyId = @CompanyId AND q.[Status] IN (3, 4, 5, 6)
    ORDER BY p.Name;

    SELECT l.Id, l.QuotationId, l.RfqLineId, l.ItemVariantId, l.Description, l.UomId, l.UomFactor, l.Qty, l.MinQty, l.UnitPrice, l.DiscountPct, l.LeadTimeDays,
           l.IsAlternative
    FROM purch.SupplierQuotationLine AS l
    JOIN purch.SupplierQuotation AS q ON q.Id = l.QuotationId
    WHERE q.RfqId = @RfqId AND q.CompanyId = @CompanyId AND q.[Status] IN (3, 4, 5, 6) AND l.RfqLineId IS NOT NULL;

    SELECT a.RfqLineId, a.QuotationLineId, a.AwardedQty, a.Reason
    FROM purch.RfqAward AS a JOIN purch.Rfq AS r ON r.Id = a.RfqId AND r.CompanyId = @CompanyId
    WHERE a.RfqId = @RfqId;
END;
GO
