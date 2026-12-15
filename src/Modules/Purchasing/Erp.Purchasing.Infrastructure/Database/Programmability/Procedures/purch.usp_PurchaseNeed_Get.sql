CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Necesarul cu liniile si sursele lor din referate (02.04 A2 3.3).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, Number, DocDate, TransactionTypeId, HorizonDate, ParamsJson, CalculatedAt, CalculatedBy, [Status], RowVersion
    FROM purch.PurchaseNeed WHERE Id = @Id AND CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.Description, l.WarehouseId, l.NeededBy, l.Origin, l.QtyBase,
           l.PurchaseUomId, l.UomFactor, l.ProjectedMinQty, l.ProjectedAtHorizonQty, l.MinQty, l.MaxQty, l.ReorderQty, l.OnOrderQty, l.PartnerId, p.Name AS PartnerName,
           l.UnitPrice, l.CurrencyCode, l.DiscountPct, l.PriceSource, l.BuyerUserId, l.[Action], l.MrpDemandId, l.IsModified, l.IsOpen, l.Notes,
           CAST(CASE WHEN v.IsActive = 0 OR i.IsActive = 0 THEN 1 ELSE 0 END AS bit) AS VariantInactive
    FROM purch.PurchaseNeedLine AS l
    JOIN purch.PurchaseNeed AS n ON n.Id = l.NeedId AND n.CompanyId = @CompanyId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.Partner AS p ON p.Id = l.PartnerId
    WHERE l.NeedId = @Id
    ORDER BY l.LineNumber;

    SELECT s.NeedLineId, s.RequestId, s.RequestLineId, s.QtyBase
    FROM purch.PurchaseNeedLineSource AS s JOIN purch.PurchaseNeedLine AS l ON l.Id = s.NeedLineId
    WHERE l.NeedId = @Id;
END;
