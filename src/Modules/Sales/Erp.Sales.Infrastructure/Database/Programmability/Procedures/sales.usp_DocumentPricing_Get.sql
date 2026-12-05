CREATE OR ALTER PROCEDURE sales.usp_DocumentPricing_Get
    @CompanyId    int,
    @DocumentType tinyint,
    @DocumentId   bigint
AS
BEGIN
    -- Preturile unei comenzi (02.03, V2 3.7–3.9, macheta v2-05): starea de aprobare a exceptiilor, liniile cu discountul regulilor, costul si marja,
    -- discounturile aplicate (LineNo gol = pe document) si exceptiile. Doar comanda (DocumentType 2).
    SET NOCOUNT ON;

    SELECT o.PriceApprovalLevel, o.PriceBlockKind, o.PxManualPct, o.PxTotalPct, o.PxMinMarginPct, o.PxBelowCost, o.ApprovedManualPct, o.ApprovedTotalPct,
           o.ApprovedMarginPct, o.ApprovedBelowCost, o.PriceReasonId, rc.Name AS PriceReasonName, o.PriceNote, o.[Status], o.RowVersion
    FROM sales.SalesOrder AS o
    LEFT JOIN sales.ReasonCode AS rc ON rc.Id = o.PriceReasonId
    WHERE o.Id = @DocumentId AND o.CompanyId = @CompanyId AND @DocumentType = 2;

    SELECT l.[LineNo], l.RuleDiscountPct, l.UnitCostRon, l.MarginPct
    FROM sales.SalesOrderLine AS l JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId
    WHERE l.SalesOrderId = @DocumentId AND o.CompanyId = @CompanyId AND @DocumentType = 2 AND l.LineKind = 1
    ORDER BY l.[LineNo];

    SELECT l.[LineNo], d.DiscountRuleId, d.Code, r.Name AS RuleName, d.IsManual, d.[Level], d.Calc, d.[Sequence], d.Pct, d.AmountPerUnit, d.Amount, d.IsPromotion,
           d.BonusQtyBase, d.BonusVariantId, bv.Code AS BonusVariantCode
    FROM sales.DocumentLineDiscount AS d
    LEFT JOIN sales.SalesOrderLine AS l ON l.Id = d.LineId
    LEFT JOIN sales.DiscountRule AS r ON r.Id = d.DiscountRuleId
    LEFT JOIN core.ItemVariant AS bv ON bv.Id = d.BonusVariantId
    WHERE d.DocumentType = @DocumentType AND d.DocumentId = @DocumentId AND d.CompanyId = @CompanyId
    ORDER BY CASE WHEN l.[LineNo] IS NULL THEN 1 ELSE 0 END, l.[LineNo], d.[Sequence];

    SELECT l.[LineNo], e.Kind, e.[Value], e.Limit, e.RequiredLevel
    FROM sales.DocumentPriceException AS e
    LEFT JOIN sales.SalesOrderLine AS l ON l.Id = e.LineId
    WHERE e.DocumentType = @DocumentType AND e.DocumentId = @DocumentId AND e.CompanyId = @CompanyId
    ORDER BY l.[LineNo], e.Kind;
END;
