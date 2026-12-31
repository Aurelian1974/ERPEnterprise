CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_LineData
    @CompanyId int,
    @PartnerId int,
    @Items     nvarchar(max)
AS
BEGIN
    -- Datele din care handlerul completeaza liniile comenzii (02.04, A3 3.3), pentru toate perechile varianta–UM dintr-o cursa. @Items = tablou JSON
    -- {ItemVariantId, UomId}; UomId gol = UM-ul implicit de cumparare: cel din catalogul furnizorului pentru varianta, altfel UM-ul de cumparare al setului,
    -- altfel UM-ul de baza. Seturile: 1 pe pereche: factorul spre baza, cota si procentul TVA implicite ale articolului, daca articolul e stocabil, UM-ul
    -- ales, codul furnizorului din catalog, termenul de livrare al catalogului si daca varianta si articolul ei sunt active; 2 conditiile furnizorului
    -- (termen de plata, moneda, termen implicit, Incoterm, mod de transport, e-mail de comanda, canal, valoare minima, confirmare ceruta, blocat), 3 setarile A3 ale firmei, 4 cotele de TVA.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Req TABLE (ItemVariantId int NOT NULL, UomId int NULL);
    INSERT INTO @Req (ItemVariantId, UomId)
    SELECT DISTINCT ItemVariantId, UomId FROM OPENJSON(ISNULL(@Items, N'[]')) WITH (ItemVariantId int '$.ItemVariantId', UomId int '$.UomId') WHERE ItemVariantId IS NOT NULL;

    SELECT x.ItemVariantId, x.UomId AS RequestedUomId, v.Code AS VariantCode, i.Id AS ItemId, i.IsStockable, i.DefaultVatRateId AS VatRateId, r.[Percent] AS VatPercent,
           ISNULL(x.UomId, ISNULL(si.PurchaseUomId, ISNULL(dp.UomId, i.BaseUomId))) AS UomId,
           (SELECT TOP (1) iu.FactorToBase FROM core.v_ItemUom AS iu
            WHERE iu.ItemId = i.Id AND iu.UomId = ISNULL(x.UomId, ISNULL(si.PurchaseUomId, ISNULL(dp.UomId, i.BaseUomId)))) AS FactorToBase,
           si.SupplierItemCode, si.LeadTimeDays, si.MinOrderQty, si.OrderMultiple, si.PurchaseUomId AS CatalogUomId,
           ps.InvoiceLineKind, CAST(CASE WHEN v.IsActive = 1 AND i.IsActive = 1 THEN 1 ELSE 0 END AS bit) AS IsActive
    FROM @Req AS x
    JOIN core.ItemVariant AS v ON v.Id = x.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.VatRate AS r ON r.Id = i.DefaultVatRateId
    LEFT JOIN purch.ItemPurchaseSettings AS ps ON ps.ItemId = i.Id
    OUTER APPLY (SELECT TOP (1) s.PurchaseUomId, s.SupplierCode AS SupplierItemCode, s.LeadTimeDays, s.MinOrderQty, s.OrderMultiple FROM purch.SupplierItem AS s
                 WHERE s.PartnerId = @PartnerId AND s.ItemVariantId = x.ItemVariantId AND s.IsActive = 1 AND (s.CompanyId IS NULL OR s.CompanyId = @CompanyId)
                 ORDER BY CASE WHEN s.IsPreferred = 1 THEN 0 ELSE 1 END, s.Id) AS si
    OUTER APPLY (SELECT TOP (1) iu.UomId FROM core.v_ItemUom AS iu WHERE iu.ItemId = i.Id AND iu.IsDefaultPurchase = 1) AS dp;

    SELECT t.PaymentTermDays, t.CurrencyCode, t.LeadTimeDays, t.Incoterm, t.IncotermPlace, t.TransportModeCode, t.OrderEmail, t.OrderChannel, t.MinOrderAmount,
           t.ConfirmationRequired, t.AutoEmailSupplier, t.IsBlocked, t.BuyerUserId, t.DefaultWarehouseId
    FROM purch.SupplierTerms AS t WHERE t.CompanyId = @CompanyId AND t.PartnerId = @PartnerId;

    -- 3 setarile A3 ale firmei, 4 cotele de TVA (procentele pentru cotele alese pe linie).
    SELECT OrderConfirmationRequired, OrderSendMode, OrderReapprovalTolerancePct FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId;
    SELECT Id, [Percent] FROM core.VatRate;
END;
