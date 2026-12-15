CREATE OR ALTER PROCEDURE purch.usp_SupplierPrice_Load
    @CompanyId int,
    @PartnerId int,
    @Date      date,
    @Variants  nvarchar(max)
AS
BEGIN
    -- Datele propunerii de pret (02.04, A1 3.6), incarcate o singura data pentru toate liniile. @Variants = tablou JSON de identificatori de variante.
    -- Seturile, in ordine: 1 liniile listelor valabile la data (liste active, expirate sau inlocuite, cu perioada de lista si de linie care contin
    -- data), 2 UM-urile articolelor cu factorul la baza si cota TVA implicita, 3 ultimele preturi din catalogul furnizorului pana la data.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @V TABLE (ItemVariantId int NOT NULL PRIMARY KEY);
    INSERT INTO @V (ItemVariantId)
    SELECT DISTINCT TRY_CAST([value] AS int) FROM OPENJSON(ISNULL(@Variants, N'[]')) WHERE TRY_CAST([value] AS int) IS NOT NULL;

    SELECT l.PriceListId, h.CurrencyCode, h.PricesIncludeVat, h.ValidFrom AS ListValidFrom, l.ItemVariantId, l.UomId, l.MinQty, l.UnitPrice, l.DiscountPct,
           l.LineValidFrom
    FROM purch.SupplierPriceListLine AS l
    JOIN purch.SupplierPriceList AS h ON h.Id = l.PriceListId
    JOIN @V AS v ON v.ItemVariantId = l.ItemVariantId
    WHERE h.CompanyId = @CompanyId AND h.PartnerId = @PartnerId AND h.Status IN (2, 3, 4)
      AND h.ValidFrom <= @Date AND (h.ValidTo IS NULL OR h.ValidTo >= @Date)
      AND (l.LineValidFrom IS NULL OR l.LineValidFrom <= @Date) AND (l.LineValidTo IS NULL OR l.LineValidTo >= @Date);

    SELECT x.ItemVariantId, iu.UomId, iu.FactorToBase,
           (SELECT TOP (1) r.[Percent] FROM core.VatRate AS r WHERE r.Id = i.DefaultVatRateId) AS VatPercent
    FROM @V AS x
    JOIN core.ItemVariant AS iv ON iv.Id = x.ItemVariantId
    JOIN core.Item AS i ON i.Id = iv.ItemId
    JOIN core.v_ItemUom AS iu ON iu.ItemId = i.Id;

    SELECT s.ItemVariantId, s.PurchaseUomId AS UomId, s.LastPrice, s.LastPriceCurrency AS CurrencyCode, s.LastPurchaseDate AS PurchaseDate
    FROM purch.SupplierItem AS s
    JOIN @V AS v ON v.ItemVariantId = s.ItemVariantId
    WHERE s.PartnerId = @PartnerId AND (s.CompanyId IS NULL OR s.CompanyId = @CompanyId) AND s.LastPrice IS NOT NULL AND s.LastPriceCurrency IS NOT NULL
      AND s.LastPurchaseDate IS NOT NULL AND s.LastPurchaseDate <= @Date;
END;
