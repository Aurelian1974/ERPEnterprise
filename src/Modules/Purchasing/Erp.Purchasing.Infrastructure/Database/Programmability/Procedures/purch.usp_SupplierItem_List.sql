CREATE OR ALTER PROCEDURE purch.usp_SupplierItem_List
    @CompanyId       int,
    @PartnerId       int = NULL,
    @ItemVariantId   int = NULL,
    @IncludeInactive bit = 0
AS
BEGIN
    -- Randurile de catalog ale firmei si cele valabile in toate firmele (02.04, A1 3.5), cu numele furnizorului, variantei si UM-ului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Id, s.CompanyId, s.PartnerId, p.Name AS PartnerName, s.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, s.SupplierCode,
           s.SupplierName, s.Gtin, s.PurchaseUomId, u.Code AS PurchaseUomCode, s.MinOrderQty, s.OrderMultiple, s.LeadTimeDays, s.IsPreferred,
           s.CountryOfOriginCode, s.LastPrice, s.LastPriceCurrency, s.LastPurchaseDate, s.Source, s.IsActive, v.IsActive AS VariantIsActive, s.RowVersion
    FROM purch.SupplierItem AS s
    JOIN core.Partner AS p ON p.Id = s.PartnerId
    JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId
    JOIN core.UnitOfMeasure AS u ON u.Id = s.PurchaseUomId
    WHERE (s.CompanyId IS NULL OR s.CompanyId = @CompanyId)
      AND (@PartnerId IS NULL OR s.PartnerId = @PartnerId)
      AND (@ItemVariantId IS NULL OR s.ItemVariantId = @ItemVariantId)
      AND (@IncludeInactive = 1 OR s.IsActive = 1)
    ORDER BY p.Name, v.Code, s.SupplierCode, s.Id;
END;
