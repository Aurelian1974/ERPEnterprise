CREATE OR ALTER PROCEDURE sales.usp_DocumentPricing_Get
    @CompanyId    int,
    @DocumentType tinyint,
    @DocumentId   bigint
AS
BEGIN
    -- Preturile unei comenzi sau oferte (02.03, V2 3.7–3.9, macheta v2-05): starea de aprobare a exceptiilor, liniile cu discountul regulilor, costul si
    -- marja, discounturile aplicate (LineNo gol = pe document) si exceptiile. Comanda (DocumentType 2) si oferta (1).
    SET NOCOUNT ON;

    DECLARE @Lines TABLE ([LineNo] smallint PRIMARY KEY, Id bigint NOT NULL, LineKind tinyint NOT NULL, RuleDiscountPct decimal(9,4) NOT NULL,
        UnitCostRon decimal(19,6) NULL, MarginPct decimal(9,4) NULL);
    IF @DocumentType = 2
    BEGIN
        SELECT o.PriceApprovalLevel, o.PriceBlockKind, o.PxManualPct, o.PxTotalPct, o.PxMinMarginPct, o.PxBelowCost, o.ApprovedManualPct, o.ApprovedTotalPct,
               o.ApprovedMarginPct, o.ApprovedBelowCost, o.PriceReasonId, rc.Name AS PriceReasonName, o.PriceNote, o.[Status], o.RowVersion
        FROM sales.SalesOrder AS o
        LEFT JOIN sales.ReasonCode AS rc ON rc.Id = o.PriceReasonId
        WHERE o.Id = @DocumentId AND o.CompanyId = @CompanyId;
        INSERT INTO @Lines
        SELECT l.[LineNo], l.Id, l.LineKind, l.RuleDiscountPct, l.UnitCostRon, l.MarginPct
        FROM sales.SalesOrderLine AS l JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId
        WHERE l.SalesOrderId = @DocumentId AND o.CompanyId = @CompanyId;
    END
    ELSE
    BEGIN
        SELECT q.PriceApprovalLevel, q.PriceBlockKind, q.PxManualPct, q.PxTotalPct, q.PxMinMarginPct, q.PxBelowCost, q.ApprovedManualPct, q.ApprovedTotalPct,
               q.ApprovedMarginPct, q.ApprovedBelowCost, q.PriceReasonId, rc.Name AS PriceReasonName, q.PriceNote, q.[Status], q.RowVersion
        FROM sales.SalesQuote AS q
        LEFT JOIN sales.ReasonCode AS rc ON rc.Id = q.PriceReasonId
        WHERE q.Id = @DocumentId AND q.CompanyId = @CompanyId AND @DocumentType = 1;
        INSERT INTO @Lines
        SELECT l.[LineNo], l.Id, l.LineKind, l.RuleDiscountPct, l.UnitCostRon, l.MarginPct
        FROM sales.SalesQuoteLine AS l JOIN sales.SalesQuote AS q ON q.Id = l.QuoteId
        WHERE l.QuoteId = @DocumentId AND q.CompanyId = @CompanyId AND @DocumentType = 1;
    END;

    SELECT [LineNo], RuleDiscountPct, UnitCostRon, MarginPct FROM @Lines WHERE LineKind = 1 ORDER BY [LineNo];

    SELECT l.[LineNo], d.DiscountRuleId, d.Code, r.Name AS RuleName, d.IsManual, d.[Level], d.Calc, d.[Sequence], d.Pct, d.AmountPerUnit, d.Amount, d.IsPromotion,
           d.BonusQtyBase, d.BonusVariantId, bv.Code AS BonusVariantCode
    FROM sales.DocumentLineDiscount AS d
    LEFT JOIN @Lines AS l ON l.Id = d.LineId
    LEFT JOIN sales.DiscountRule AS r ON r.Id = d.DiscountRuleId
    LEFT JOIN core.ItemVariant AS bv ON bv.Id = d.BonusVariantId
    WHERE d.DocumentType = @DocumentType AND d.DocumentId = @DocumentId AND d.CompanyId = @CompanyId
    ORDER BY CASE WHEN l.[LineNo] IS NULL THEN 1 ELSE 0 END, l.[LineNo], d.[Sequence];

    SELECT l.[LineNo], e.Kind, e.[Value], e.Limit, e.RequiredLevel
    FROM sales.DocumentPriceException AS e
    LEFT JOIN @Lines AS l ON l.Id = e.LineId
    WHERE e.DocumentType = @DocumentType AND e.DocumentId = @DocumentId AND e.CompanyId = @CompanyId
    ORDER BY l.[LineNo], e.Kind;
END;
