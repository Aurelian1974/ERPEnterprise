CREATE OR ALTER PROCEDURE sales.usp_PriceChange_List
    @CompanyId   int,
    @Id          int = NULL,
    @PriceListId int = NULL,
    @Status      tinyint = NULL
AS
BEGIN
    -- Modificarile de pret ale firmei (02.03, V2 3.3; macheta v2-02), sau una singura (@Id). La @Id se intorc si randurile (setul 2).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Number, c.PriceListId, l.Code AS PriceListCode, l.Name AS PriceListName, l.Kind AS PriceListKind, l.CurrencyCode, c.Name,
           c.EffectiveFrom, c.EffectiveTo, c.Method, c.Value, c.SourcePriceListId, s.Code AS SourcePriceListCode, c.RoundingRuleId, c.FilterItemGroupId,
           c.FilterItemId, c.Status, c.PreparedBy, pu.DisplayName AS PreparedByName, c.SubmittedAt, c.ApprovedBy, au.DisplayName AS ApprovedByName,
           c.ApprovedAt, c.AppliedAt, c.CancelledAt, c.Notes, c.CreatedAt,
           (SELECT COUNT(*) FROM sales.PriceChangeLine AS x WHERE x.PriceChangeId = c.Id AND x.IsExcluded = 0) AS LineCount,
           c.RowVersion
    FROM sales.PriceChange AS c
    JOIN sales.PriceList AS l ON l.Id = c.PriceListId
    LEFT JOIN sales.PriceList AS s ON s.Id = c.SourcePriceListId
    JOIN core.[User] AS pu ON pu.Id = c.PreparedBy
    LEFT JOIN core.[User] AS au ON au.Id = c.ApprovedBy
    WHERE c.CompanyId = @CompanyId
      AND (@Id IS NULL OR c.Id = @Id)
      AND (@PriceListId IS NULL OR c.PriceListId = @PriceListId)
      AND (@Status IS NULL OR c.Status = @Status)
    ORDER BY c.EffectiveFrom DESC, c.Id DESC;

    IF @Id IS NOT NULL
        SELECT x.Id, x.ItemVariantId, x.ItemId, v.Code AS VariantCode, v.Name AS VariantName, i.Code AS ItemCode, i.Name AS ItemName, x.MinQty, x.OldPrice,
               x.CalculatedPrice, x.NewPrice, x.MinPrice, x.UnitCostRon, x.IsExcluded
        FROM sales.PriceChangeLine AS x
        JOIN sales.PriceChange AS c ON c.Id = x.PriceChangeId AND c.CompanyId = @CompanyId
        LEFT JOIN core.ItemVariant AS v ON v.Id = x.ItemVariantId
        JOIN core.Item AS i ON i.Id = COALESCE(x.ItemId, v.ItemId)
        WHERE x.PriceChangeId = @Id
        ORDER BY i.Code, v.Code, x.MinQty;
END;
