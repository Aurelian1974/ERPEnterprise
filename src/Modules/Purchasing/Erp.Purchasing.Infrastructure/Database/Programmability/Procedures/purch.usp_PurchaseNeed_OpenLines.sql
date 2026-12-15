CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_OpenLines
    @CompanyId int,
    @Variants  nvarchar(max)
AS
BEGIN
    -- Liniile validate cu rest pe ORDER (02.04 A2 6, IPurchaseNeedReader).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT l.Id AS NeedLineId, l.ItemVariantId, l.WarehouseId,
           l.QtyBase - ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseNeed' AND d.SourceLineId = l.Id
                               AND d.ConsumptionGroup = 'ORDER' AND d.State IN (1, 2)), 0) AS OpenQtyBase,
           l.NeededBy, l.Origin, l.[Action]
    FROM purch.PurchaseNeed AS n JOIN purch.PurchaseNeedLine AS l ON l.NeedId = n.Id
    WHERE n.CompanyId = @CompanyId AND n.[Status] = 3 AND l.IsOpen = 1 AND l.ItemVariantId IS NOT NULL AND l.WarehouseId IS NOT NULL
      AND l.ItemVariantId IN (SELECT CAST([value] AS int) FROM OPENJSON(@Variants));
END;
