CREATE OR ALTER PROCEDURE sales.usp_DiscountRule_Get
    @CompanyId int,
    @Id        int,
    @Today     date
AS
BEGIN
    -- Fisa regulii de discount (V2 3.6): antetul, conditiile cu numele tintei, pragurile si rolurile.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT r.Id, r.Code, r.Name, r.Kind, r.[Level], r.Calc, r.[Value], r.IsEditable, r.MaxValue, r.TierBasis, r.CurrencyCode, r.IsPromotion, r.ExclusiveGroup,
           r.Priority, r.Presentation, r.DocumentTypes, r.PaymentMethodId, r.MinDocumentAmount, r.BuyQty, r.FreeItemVariantId,
           fv.Code AS FreeItemVariantCode, r.FreeQty, r.MaxFreeQty, r.FreeGoodsVatTreatment, r.ValidFrom, r.ValidTo,
           CAST(CASE WHEN r.[Status] = 2 AND r.ValidTo < @Today THEN 4 ELSE r.[Status] END AS tinyint) AS [Status], r.Notes, r.RowVersion
    FROM sales.DiscountRule AS r
    LEFT JOIN core.ItemVariant AS fv ON fv.Id = r.FreeItemVariantId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    SELECT t.TargetKind, t.TargetId, t.IsExcluded,
           CASE t.TargetKind WHEN 1 THEN (SELECT x.Name FROM core.Partner AS x WHERE x.Id = t.TargetId)
                             WHEN 2 THEN (SELECT x.Name FROM sales.CustomerGroup AS x WHERE x.Id = t.TargetId)
                             WHEN 3 THEN (SELECT x.Name FROM sales.SalesChannel AS x WHERE x.Id = t.TargetId)
                             WHEN 4 THEN (SELECT x.Name FROM sales.SalesZone AS x WHERE x.Id = t.TargetId)
                             WHEN 5 THEN (SELECT x.Name FROM sales.SalesAgent AS x WHERE x.Id = t.TargetId)
                             WHEN 6 THEN (SELECT ISNULL(x.Code, N'#' + CONVERT(nvarchar(12), x.Id)) FROM sales.CustomerDeliveryPoint AS x WHERE x.Id = t.TargetId)
                             WHEN 7 THEN (SELECT x.Name FROM sales.PriceList AS x WHERE x.Id = t.TargetId)
                             WHEN 8 THEN (SELECT x.Code FROM core.TransactionType AS x WHERE x.Id = t.TargetId)
                             WHEN 9 THEN (SELECT x.Code FROM core.ItemVariant AS x WHERE x.Id = t.TargetId)
                             WHEN 10 THEN (SELECT x.Name FROM core.Item AS x WHERE x.Id = t.TargetId)
                             WHEN 13 THEN (SELECT x.Name FROM core.ItemGroup AS x WHERE x.Id = t.TargetId) END AS TargetName
    FROM sales.DiscountRuleTarget AS t
    WHERE t.DiscountRuleId = @Id AND EXISTS (SELECT 1 FROM sales.DiscountRule AS r WHERE r.Id = @Id AND r.CompanyId = @CompanyId)
    ORDER BY t.TargetKind, t.TargetId;

    SELECT t.Threshold, t.[Value] FROM sales.DiscountRuleTier AS t
    WHERE t.DiscountRuleId = @Id AND EXISTS (SELECT 1 FROM sales.DiscountRule AS r WHERE r.Id = @Id AND r.CompanyId = @CompanyId)
    ORDER BY t.Threshold;

    SELECT rr.RoleId FROM sales.DiscountRuleRole AS rr
    WHERE rr.DiscountRuleId = @Id AND EXISTS (SELECT 1 FROM sales.DiscountRule AS r WHERE r.Id = @Id AND r.CompanyId = @CompanyId)
    ORDER BY rr.RoleId;
END;
