CREATE OR ALTER PROCEDURE purch.usp_SupplierMatch_Load
    @CompanyId int,
    @PartnerId int,
    @Codes     nvarchar(max) = NULL,
    @Names     nvarchar(max) = NULL
AS
BEGIN
    -- Datele potrivirii liniilor primite (02.04, A1 4.3), incarcate o singura data pentru tot documentul. @Codes = tablou JSON de texte: codurile
    -- cumparatorului si GTIN-urile din linii; @Names = tablou JSON cu denumirile lor normalizate, taiate la 300. SP-07, exceptie: listele de texte raman JSON pana la
    -- tipul generic de la R201. Varianta si articolul ei sunt active in toate seturile: dezactivarea si unificarea scriu numai articolul.
    -- Seturile, in ordine: 1 catalogul activ al furnizorului (Source 1 = scris de om, 2 = importat, 3 = invatat din potriviri; CompanyId NULL = al tuturor firmelor),
    -- 2 regulile pe denumire, 3 maparile UM-ului furnizorului, 4 codurile UN/ECE ale UM-urilor, 5 variantele dupa cod (SKU), 6 variantele dupa cod de bare,
    -- 7 variantele legate de aceleasi denumiri in catalogul altor furnizori, 8 articolul implicit al furnizorului, cat e nestocabil, 9 unitatile furnizorului tinute minte
    -- pe randurile de catalog (R312).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Id, s.ItemVariantId, s.SupplierCode, s.SupplierNameSearch, s.Gtin, s.PurchaseUomId, s.Source, s.CompanyId
    FROM purch.SupplierItem AS s
    JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId AND v.IsActive = 1
    JOIN core.Item AS i ON i.Id = v.ItemId AND i.IsActive = 1
    WHERE s.PartnerId = @PartnerId AND s.IsActive = 1 AND (s.CompanyId IS NULL OR s.CompanyId = @CompanyId);

    SELECT r.Id, r.PatternSearch, r.ItemVariantId, r.Priority, r.CostCenterId, r.ProjectId
    FROM purch.SupplierItemMatchRule AS r
    JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId AND v.IsActive = 1
    JOIN core.Item AS i ON i.Id = v.ItemId AND i.IsActive = 1
    WHERE r.CompanyId = @CompanyId AND r.PartnerId = @PartnerId AND r.IsActive = 1;

    SELECT SupplierUomCode, ItemVariantId, UomId FROM purch.SupplierUomMap WHERE PartnerId = @PartnerId;

    SELECT Id AS UomId, UneceCode FROM core.UnitOfMeasure WHERE IsActive = 1;

    SELECT c.Code, v.Id AS ItemVariantId
    FROM (SELECT DISTINCT [value] AS Code FROM OPENJSON(ISNULL(@Codes, N'[]'))) AS c
    JOIN core.ItemVariant AS v ON v.CodeKey = UPPER(c.Code) AND v.IsActive = 1
    JOIN core.Item AS i ON i.Id = v.ItemId AND i.IsActive = 1;

    SELECT c.Code, b.VariantId AS ItemVariantId
    FROM (SELECT DISTINCT [value] AS Code FROM OPENJSON(ISNULL(@Codes, N'[]'))) AS c
    CROSS APPLY core.fn_ItemBarcode_Resolve(LEFT(c.Code, 50)) AS b
    JOIN core.Item AS i ON i.Id = b.ItemId AND i.IsActive = 1;

    SELECT s.SupplierNameSearch, s.ItemVariantId, s.PurchaseUomId
    FROM (SELECT DISTINCT LEFT([value], 300) AS NameSearch FROM OPENJSON(ISNULL(@Names, N'[]'))) AS n
    JOIN purch.SupplierItem AS s ON s.SupplierNameSearch = n.NameSearch AND s.IsActive = 1 AND s.PartnerId <> @PartnerId
                                AND (s.CompanyId IS NULL OR s.CompanyId = @CompanyId)
    JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId AND v.IsActive = 1
    JOIN core.Item AS i ON i.Id = v.ItemId AND i.IsActive = 1
    GROUP BY s.SupplierNameSearch, s.ItemVariantId, s.PurchaseUomId
    ORDER BY MIN(s.Id);

    SELECT v.Id
    FROM purch.SupplierTerms AS t
    JOIN core.ItemVariant AS v ON v.Id = t.DefaultItemVariantId AND v.IsActive = 1
    JOIN core.Item AS i ON i.Id = v.ItemId AND i.IsActive = 1 AND i.IsStockable = 0
    WHERE t.CompanyId = @CompanyId AND t.PartnerId = @PartnerId;

    SELECT u.SupplierItemId, u.SupplierUomCode
    FROM purch.SupplierItem AS s
    JOIN purch.SupplierItemUnit AS u ON u.SupplierItemId = s.Id
    WHERE s.PartnerId = @PartnerId AND s.IsActive = 1 AND (s.CompanyId IS NULL OR s.CompanyId = @CompanyId);
END;
