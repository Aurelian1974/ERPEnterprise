CREATE OR ALTER PROCEDURE purch.usp_SupplierItem_ListForVariant
    @CompanyId     int,
    @ItemVariantId int
AS
BEGIN
    -- Randurile active de catalog ale unei variante, pentru ISupplierCatalog.ListForVariantAsync (02.04, A1 6): preferatul primul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Id, s.CompanyId, s.PartnerId, s.ItemVariantId, s.SupplierCode, s.SupplierName, s.Gtin, s.PurchaseUomId, s.MinOrderQty, s.OrderMultiple,
           s.LeadTimeDays, s.IsPreferred, s.LastPrice, s.LastPriceCurrency, s.LastPurchaseDate
    FROM purch.SupplierItem AS s
    WHERE s.ItemVariantId = @ItemVariantId AND s.IsActive = 1 AND (s.CompanyId IS NULL OR s.CompanyId = @CompanyId)
    ORDER BY s.IsPreferred DESC, s.PartnerId, s.Id;
END;
