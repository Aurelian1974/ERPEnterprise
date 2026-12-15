CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_ItemData
    @CompanyId  int,
    @VariantIds core.IdList READONLY
AS
BEGIN
    -- Datele variantelor de pe referat (02.04 A2 4.1 pasul 1): UM-ul implicit de cumparare din setul articolului (altfel baza) si propunerile de pret estimat pe UM
    -- de baza, in lei: lista furnizorului preferat (pretul activ al furnizorului marcat preferat in catalog, in lei), ultimul pret de achizitie (ultimul NIR validat
    -- al firmei) — costul mediu din stoc il citeste aplicatia din Stocuri, cand exista.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT v.Id AS ItemVariantId, i.Id AS ItemId, i.IsStockable, i.ItemType, ISNULL(p.UomId, b.UomId) AS UomId, ISNULL(p.FactorToBase, 1) AS UomFactor,
           CAST(pl.Price AS decimal(19,6)) AS PreferredListPrice, CAST(lp.UnitCost AS decimal(19,6)) AS LastPurchasePrice, CAST(NULL AS decimal(19,6)) AS AverageCost
    FROM @VariantIds AS x
    JOIN core.ItemVariant AS v ON v.Id = x.Id
    JOIN core.Item AS i ON i.Id = v.ItemId
    OUTER APPLY (SELECT TOP (1) l.UomId FROM core.UomSetLine AS l WHERE l.UomSetId = i.UomSetId AND l.IsBase = 1) AS b
    OUTER APPLY (SELECT TOP (1) l.UomId, l.FactorToBase FROM core.UomSetLine AS l WHERE l.UomSetId = i.UomSetId AND l.IsDefaultPurchase = 1) AS p
    OUTER APPLY (SELECT TOP (1) gl.UnitCostRon AS UnitCost
                 FROM purch.GoodsReceiptLine AS gl JOIN purch.GoodsReceipt AS g ON g.Id = gl.ReceiptId AND g.CompanyId = @CompanyId AND g.[Status] = 3 AND g.ReversalOfId IS NULL
                 WHERE gl.ItemVariantId = v.Id AND gl.AcceptedQtyBase > 0
                 ORDER BY g.ReceiptDate DESC, gl.Id DESC) AS lp
    OUTER APPLY (SELECT TOP (1) CONVERT(decimal(19,6), pll.UnitPrice * (1 - pll.DiscountPct / 100)) AS Price
                 FROM purch.SupplierItem AS si
                 JOIN purch.SupplierPriceList AS pl2 ON pl2.PartnerId = si.PartnerId AND pl2.CompanyId = @CompanyId AND pl2.[Status] = 2 AND pl2.CurrencyCode = 'RON'
                 JOIN purch.SupplierPriceListLine AS pll ON pll.PriceListId = pl2.Id AND pll.ItemVariantId = v.Id AND pll.UomId = b.UomId
                 WHERE si.ItemVariantId = v.Id AND si.IsPreferred = 1 AND si.IsActive = 1 AND (si.CompanyId = @CompanyId OR si.CompanyId IS NULL)
                 ORDER BY pll.MinQty, pl2.ValidFrom DESC) AS pl;
END;
