CREATE OR ALTER PROCEDURE purch.usp_Rfq_NeedLines
    @CompanyId int,
    @NeedId    bigint
AS
BEGIN
    -- Liniile necesarului de pus in cereri de oferta (02.04 A2 4.3 pasul 4): UM-ul liniei (de cumparare, altfel cel al referatului pentru linia necodificata, altfel
    -- UM-ul de baza al articolului) cu factorul, pretul propus si achizitorul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id AS NeedLineId, l.ItemVariantId, l.Description, l.WarehouseId,
           COALESCE(l.PurchaseUomId, rq.UomId, i.BaseUomId) AS UomId,
           CASE WHEN l.PurchaseUomId IS NOT NULL THEN l.UomFactor WHEN rq.UomId IS NOT NULL THEN rq.UomFactor ELSE 1 END AS UomFactor,
           l.QtyBase, l.NeededBy, l.BuyerUserId, l.UnitPrice, l.CurrencyCode, l.DiscountPct
    FROM purch.PurchaseNeedLine AS l
    JOIN purch.PurchaseNeed AS n ON n.Id = l.NeedId AND n.CompanyId = @CompanyId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    OUTER APPLY (SELECT TOP (1) rl.UomId, rl.UomFactor FROM purch.PurchaseNeedLineSource AS s JOIN purch.PurchaseRequestLine AS rl ON rl.Id = s.RequestLineId
                 WHERE s.NeedLineId = l.Id ORDER BY s.RequestLineId) AS rq
    WHERE l.NeedId = @NeedId AND l.QtyBase > 0
    ORDER BY l.LineNumber;
END;
GO
