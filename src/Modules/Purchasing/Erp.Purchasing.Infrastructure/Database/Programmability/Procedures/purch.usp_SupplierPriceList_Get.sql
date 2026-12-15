CREATE OR ALTER PROCEDURE purch.usp_SupplierPriceList_Get
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- O lista de preturi cu liniile ei (02.04, A1 3.6). Seturile: 1 antetul (gol daca lista nu exista in firma), 2 liniile cu varianta si UM-ul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT h.Id, h.PartnerId, p.Name AS PartnerName, h.Code, h.Name, h.CurrencyCode, h.PricesIncludeVat, h.ValidFrom, h.ValidTo, h.SourceQuotationId,
           h.Status, h.Notes, (SELECT COUNT(*) FROM purch.SupplierPriceListLine AS l WHERE l.PriceListId = h.Id) AS LineCount, h.RowVersion
    FROM purch.SupplierPriceList AS h
    JOIN core.Partner AS p ON p.Id = h.PartnerId
    WHERE h.Id = @Id AND h.CompanyId = @CompanyId;

    SELECT l.Id, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.UomId, u.Code AS UomCode, l.MinQty, l.UnitPrice, l.DiscountPct,
           l.LineValidFrom AS ValidFrom, l.LineValidTo AS ValidTo
    FROM purch.SupplierPriceListLine AS l
    JOIN purch.SupplierPriceList AS h ON h.Id = l.PriceListId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    WHERE l.PriceListId = @Id AND h.CompanyId = @CompanyId
    ORDER BY v.Code, u.Code, l.MinQty, l.LineValidFrom, l.Id;
END;
