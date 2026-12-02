CREATE OR ALTER PROCEDURE purch.usp_SupplierMatch_Load
    @CompanyId int,
    @PartnerId int,
    @Codes     nvarchar(max) = NULL
AS
BEGIN
    -- Datele potrivirii liniilor primite (02.04, A1 4.3), incarcate o singura data pentru tot documentul. @Codes = tablou JSON de texte: codurile
    -- cumparatorului si GTIN-urile din linii. Seturile, in ordine: 1 catalogul activ al furnizorului (variante active), 2 regulile pe denumire,
    -- 3 maparile UM-ului furnizorului, 4 codurile UN/ECE ale UM-urilor, 5 variantele dupa cod (SKU), 6 variantele dupa cod de bare.
    SET NOCOUNT ON;

    SELECT s.Id, s.ItemVariantId, s.SupplierCode, s.SupplierNameSearch, s.Gtin, s.PurchaseUomId
    FROM purch.SupplierItem AS s
    JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId AND v.IsActive = 1
    WHERE s.PartnerId = @PartnerId AND s.IsActive = 1 AND (s.CompanyId IS NULL OR s.CompanyId = @CompanyId);

    SELECT r.Id, r.PatternSearch, r.ItemVariantId, r.Priority, r.CostCenterId, r.ProjectId
    FROM purch.SupplierItemMatchRule AS r
    JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId AND v.IsActive = 1
    WHERE r.CompanyId = @CompanyId AND r.PartnerId = @PartnerId AND r.IsActive = 1;

    SELECT SupplierUomCode, ItemVariantId, UomId FROM purch.SupplierUomMap WHERE PartnerId = @PartnerId;

    SELECT Id AS UomId, UneceCode FROM core.UnitOfMeasure WHERE IsActive = 1;

    SELECT c.Code, v.Id AS ItemVariantId
    FROM (SELECT DISTINCT [value] AS Code FROM OPENJSON(ISNULL(@Codes, N'[]'))) AS c
    JOIN core.ItemVariant AS v ON v.CodeKey = UPPER(c.Code) AND v.IsActive = 1;

    SELECT c.Code, v.Id AS ItemVariantId
    FROM (SELECT DISTINCT [value] AS Code FROM OPENJSON(ISNULL(@Codes, N'[]'))) AS c
    JOIN core.ItemBarcode AS b ON b.Barcode = c.Code AND b.IsActive = 1
    JOIN core.ItemVariant AS v ON v.ItemId = b.ItemId AND v.IsActive = 1;
END;
