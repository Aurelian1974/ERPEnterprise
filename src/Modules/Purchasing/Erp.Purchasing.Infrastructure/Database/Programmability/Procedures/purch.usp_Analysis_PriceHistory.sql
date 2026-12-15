CREATE OR ALTER PROCEDURE purch.usp_Analysis_PriceHistory
    @CompanyId     int,
    @ItemVariantId int,
    @From          date,
    @To            date
AS
BEGIN
    -- Istoricul pretului unei variante (02.04 A7 3.7): pretul facturat (lei pe UM de baza) si costul complet la receptie, pe furnizori si date, plus pretul din
    -- lista activa si ultima oferta (al doilea set).
    -- Pe furnizorul si varianta efective (N5.7): istoricul include si varianta implicita a articolelor unite in @ItemVariantId (core.v_ItemVariantEffective).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH F AS (
        SELECT f.CompanyId, f.FactType, f.FactDate, f.ValueRon, f.QtyBase, f.FullCostRon, f.DocType, f.DocId,
               COALESCE(pe.EffectivePartnerId, f.PartnerId) AS PartnerId, COALESCE(ve.EffectiveItemVariantId, f.ItemVariantId) AS ItemVariantId
        FROM purch.vw_PurchaseFact AS f
        LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = f.PartnerId
        LEFT JOIN core.v_ItemVariantEffective AS ve ON ve.ItemVariantId = f.ItemVariantId)
    SELECT f.FactDate, f.FactType, f.PartnerId, p.Name AS PartnerName, f.DocType, f.DocId, f.QtyBase,
           CONVERT(decimal(19,6), CASE WHEN f.QtyBase = 0 THEN 0 ELSE f.ValueRon / f.QtyBase END) AS UnitPriceRon,
           CONVERT(decimal(19,6), CASE WHEN f.QtyBase = 0 OR f.FullCostRon IS NULL THEN NULL ELSE f.FullCostRon / f.QtyBase END) AS UnitCostRon
    FROM F AS f JOIN core.Partner AS p ON p.Id = f.PartnerId
    WHERE f.CompanyId = @CompanyId AND f.ItemVariantId = @ItemVariantId AND f.FactType IN (2, 3) AND f.FactDate BETWEEN @From AND @To AND f.QtyBase > 0
    ORDER BY f.FactDate, f.FactType;

    SELECT N'List' AS Source, l.PartnerId, p.Name AS PartnerName, l.CurrencyCode, pl.UnitPrice, pl.MinQty, l.ValidFrom AS Since
    FROM purch.SupplierPriceList AS l JOIN purch.SupplierPriceListLine AS pl ON pl.PriceListId = l.Id JOIN core.Partner AS p ON p.Id = l.PartnerId
    WHERE l.CompanyId = @CompanyId AND l.[Status] = 2 AND pl.ItemVariantId = @ItemVariantId AND (l.ValidTo IS NULL OR l.ValidTo >= @To)
    UNION ALL
    SELECT TOP (1) N'Quotation', q.PartnerId, p.Name, q.CurrencyCode, ql.UnitPrice, ql.MinQty, q.QuoteDate
    FROM purch.SupplierQuotation AS q JOIN purch.SupplierQuotationLine AS ql ON ql.QuotationId = q.Id JOIN core.Partner AS p ON p.Id = q.PartnerId
    WHERE q.CompanyId = @CompanyId AND ql.ItemVariantId = @ItemVariantId AND q.[Status] IN (3, 4, 5, 6)
    ORDER BY 7 DESC;
END;
GO
