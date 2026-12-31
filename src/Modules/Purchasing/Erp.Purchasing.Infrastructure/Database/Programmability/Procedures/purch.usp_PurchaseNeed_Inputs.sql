CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_Inputs
    @CompanyId    int,
    @WarehouseIds core.IdList READONLY,
    @ExcludeNeedId bigint = NULL
AS
BEGIN
    -- Datele calculului de necesar (02.04 A2 4.2), pe gestiunile date: 1 liniile referatelor aprobate cu rest pe NEED; 2 variantele stocabile active (candidatii
    -- stocului minim si ai MRP); 3 ce e pe drum si nu e in proiectatul Stocurilor (regula 5): ciornele, comenzile in aprobare si cele aprobate netrimise, plus liniile
    -- deschise ale altor necesare; 4 furnizorul propus al variantei (preferat in catalog, pe firma apoi pe grup; altfel cel al ultimei achizitii; la aceeasi data, randul
    -- scris sau importat inaintea celui invatat, care nu are termen, minim si multiplu, apoi randul firmei inaintea celui general)
    -- cu termenul, minimul, multiplul si UM-ul lui de cumparare; 5 randurile MRP active.
    -- @WarehouseIds = gestiunile calculului (core.IdList).
    -- Cifrele (SP-29): PurchaseRequest.Status 3 Aprobat; PurchaseRequestLine.LineStatus 1 linie activa (2 respinsa); PurchaseOrder.Status 1 Ciorna, 2 In aprobare,
    -- 5 Aprobata (netrimisa); PurchaseNeed.Status 1 Ciorna, 3 Validat; PurchaseNeedLine.Action 1 De comandat; SupplierItem.Source 3 invatat;
    -- MrpDemand.State 1 activa; core.DocumentLink.State: 1 legatura in ciorna, 2 activa (0 inactiva).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id AS RequestId, l.Id AS RequestLineId, l.ItemVariantId, l.Description, ISNULL(l.WarehouseId, r.WarehouseId) AS WarehouseId, l.NeededBy,
           CONVERT(decimal(19,6), ISNULL(l.ApprovedQty, l.Qty) * l.UomFactor
             - ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseRequest' AND d.SourceLineId = l.Id
                         AND d.ConsumptionGroup = 'NEED' AND d.State IN (1, 2)), 0)
             -- Restul inchis manual (ClosePurchaseRequestLine) nu mai intra in necesar.
             - ISNULL((SELECT TOP (1) cl.ClosedQty FROM core.DocumentLineClosure AS cl WHERE cl.SourceDocumentType = 'Purchasing.PurchaseRequest'
                         AND cl.SourceLineId = l.Id AND cl.ConsumptionGroup = 'NEED' AND cl.ReopenedAt IS NULL), 0)) AS AvailableQtyBase,
           l.SuggestedPartnerId, r.[Priority]
    FROM purch.PurchaseRequest AS r
    JOIN purch.PurchaseRequestLine AS l ON l.RequestId = r.Id AND l.LineStatus = 1
    WHERE r.CompanyId = @CompanyId AND r.[Status] = 3
      AND (ISNULL(l.WarehouseId, r.WarehouseId) IS NULL OR EXISTS (SELECT 1 FROM @WarehouseIds AS w WHERE w.Id = ISNULL(l.WarehouseId, r.WarehouseId)))
    ORDER BY l.NeededBy, r.Id, l.LineNumber;

    SELECT TOP (5000) v.Id FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId
    WHERE v.IsActive = 1 AND i.IsActive = 1 AND i.IsStockable = 1 ORDER BY v.Id;

    SELECT x.ItemVariantId, x.WarehouseId, SUM(x.QtyBase) AS QtyBase
    FROM (
        SELECT l.ItemVariantId, o.DeliveryWarehouseId AS WarehouseId, l.QtyBase
        FROM purch.PurchaseOrder AS o JOIN purch.PurchaseOrderLine AS l ON l.OrderId = o.Id
        WHERE o.CompanyId = @CompanyId AND o.[Status] IN (1, 2, 5) AND l.IsClosed = 0
        UNION ALL
        SELECT nl.ItemVariantId, nl.WarehouseId, nl.QtyBase
        FROM purch.PurchaseNeed AS n JOIN purch.PurchaseNeedLine AS nl ON nl.NeedId = n.Id
        WHERE n.CompanyId = @CompanyId AND n.[Status] IN (1, 3) AND nl.IsOpen = 1 AND nl.[Action] = 1 AND nl.ItemVariantId IS NOT NULL
          AND (@ExcludeNeedId IS NULL OR n.Id <> @ExcludeNeedId)
    ) AS x
    JOIN @WarehouseIds AS w ON w.Id = x.WarehouseId
    GROUP BY x.ItemVariantId, x.WarehouseId;

    SELECT v.Id AS ItemVariantId, s.PartnerId, s.LeadTimeDays, s.MinOrderQty, s.OrderMultiple, s.PurchaseUomId,
           CONVERT(decimal(19,6), ISNULL(f.FactorToBase, 1)) AS UomFactor, st.LeadTimeDays AS TermsLeadTimeDays, st.BuyerUserId, st.CurrencyCode,
           CAST(CASE WHEN st.IsBlocked = 1 THEN 1 ELSE 0 END AS bit) AS IsBlocked
    FROM core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId AND i.IsStockable = 1 AND i.IsActive = 1
    CROSS APPLY (SELECT TOP (1) si.PartnerId, si.LeadTimeDays, si.MinOrderQty, si.OrderMultiple, si.PurchaseUomId
                 FROM purch.SupplierItem AS si
                 WHERE si.ItemVariantId = v.Id AND si.IsActive = 1 AND (si.CompanyId = @CompanyId OR si.CompanyId IS NULL)
                 ORDER BY si.IsPreferred DESC, CASE WHEN si.IsPreferred = 1 AND si.CompanyId IS NULL THEN 1 ELSE 0 END, si.LastPurchaseDate DESC,
                          CASE WHEN si.Source = 3 THEN 1 ELSE 0 END, CASE WHEN si.CompanyId IS NULL THEN 1 ELSE 0 END, si.Id) AS s
    LEFT JOIN core.UomSetLine AS f ON f.UomSetId = i.UomSetId AND f.UomId = s.PurchaseUomId
    LEFT JOIN purch.SupplierTerms AS st ON st.CompanyId = @CompanyId AND st.PartnerId = s.PartnerId
    WHERE v.IsActive = 1;

    SELECT m.Id, m.ItemVariantId, m.WarehouseId, m.QtyBase, m.NeededBy
    FROM purch.MrpDemand AS m JOIN @WarehouseIds AS w ON w.Id = m.WarehouseId
    WHERE m.CompanyId = @CompanyId AND m.[State] = 1;
END;
