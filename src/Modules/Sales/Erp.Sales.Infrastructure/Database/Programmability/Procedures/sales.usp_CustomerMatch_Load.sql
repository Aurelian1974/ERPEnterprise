CREATE OR ALTER PROCEDURE sales.usp_CustomerMatch_Load
    @CompanyId int,
    @PartnerId int,
    @Codes     nvarchar(max) = NULL
AS
BEGIN
    -- Datele potrivirii liniilor primite de la client (02.03, V1 4.4), incarcate o singura data pentru tot documentul. @Codes = tablou JSON de texte:
    -- codurile noastre si GTIN-urile din linii. Seturile, in ordine: 1 catalogul activ al clientului (variante active), 2 codurile UN/ECE ale UM-urilor,
    -- 3 variantele dupa cod (SKU), 4 variantele dupa cod de bare (cu UM-ul codului, daca e legat de unul).
    SET NOCOUNT ON;

    SELECT c.Id, c.ItemVariantId, c.CustomerCode, c.CustomerNameSearch, c.OrderUomId
    FROM sales.CustomerItem AS c
    JOIN core.ItemVariant AS v ON v.Id = c.ItemVariantId AND v.IsActive = 1
    WHERE c.PartnerId = @PartnerId AND c.IsActive = 1 AND (c.CompanyId IS NULL OR c.CompanyId = @CompanyId);

    SELECT Id AS UomId, UneceCode FROM core.UnitOfMeasure WHERE IsActive = 1 AND UneceCode IS NOT NULL;

    SELECT c.Code, v.Id AS ItemVariantId, CAST(NULL AS int) AS UomId
    FROM (SELECT DISTINCT [value] AS Code FROM OPENJSON(ISNULL(@Codes, N'[]'))) AS c
    JOIN core.ItemVariant AS v ON v.CodeKey = UPPER(c.Code) AND v.IsActive = 1;

    SELECT c.Code, v.Id AS ItemVariantId, b.UomId
    FROM (SELECT DISTINCT [value] AS Code FROM OPENJSON(ISNULL(@Codes, N'[]'))) AS c
    JOIN core.ItemBarcode AS b ON b.Barcode = c.Code AND b.IsActive = 1
    JOIN core.ItemVariant AS v ON v.ItemId = b.ItemId AND v.IsActive = 1;
END;
