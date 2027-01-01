CREATE OR ALTER FUNCTION purch.fn_DefaultPurchaseUom (@CompanyId int, @PartnerId int, @ItemVariantId int)
RETURNS TABLE
AS
-- UM-ul implicit de cumparare al variantei, cand linia nu il spune (02.04, A3 3.3): cel din catalogul furnizorului (randul firmei sau cel general, intai cel preferat),
-- altfel UM-ul de cumparare al articolului (exceptia lui inaintea liniei din set; pot fi implicite amandoua), altfel UM-ul de baza. Il folosesc datele liniilor
-- (purch.usp_PurchaseOrder_LineData) si sursele propuse in inbox-ul e-Factura (purch.usp_EInvoiceInbox_ProposeSources, R315), ca linia fara UM sa fie comparata cu aceeasi
-- cantitate cu care se inregistreaza. Un rand pe varianta.
RETURN
    SELECT COALESCE(si.PurchaseUomId, dp.UomId, i.BaseUomId) AS UomId
    FROM core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId
    OUTER APPLY (SELECT TOP (1) s.PurchaseUomId FROM purch.SupplierItem AS s
                 WHERE s.PartnerId = @PartnerId AND s.ItemVariantId = v.Id AND s.IsActive = 1 AND (s.CompanyId IS NULL OR s.CompanyId = @CompanyId)
                 ORDER BY CASE WHEN s.IsPreferred = 1 THEN 0 ELSE 1 END, s.Id) AS si
    OUTER APPLY (SELECT TOP (1) iu.UomId FROM core.v_ItemUom AS iu WHERE iu.ItemId = i.Id AND iu.IsDefaultPurchase = 1
                 ORDER BY CASE WHEN EXISTS (SELECT 1 FROM core.ItemUom AS x WHERE x.ItemId = i.Id AND x.UomId = iu.UomId) THEN 0 ELSE 1 END, iu.UomId) AS dp
    WHERE v.Id = @ItemVariantId;
