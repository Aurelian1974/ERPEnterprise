CREATE OR ALTER PROCEDURE sales.usp_PriceListLine_List
    @CompanyId     int,
    @PriceListId   int = NULL,
    @ItemVariantId int = NULL,
    @ItemId        int = NULL,
    @Search        nvarchar(100) = NULL,
    @View          tinyint = 2,
    @Today         date
AS
BEGIN
    -- Liniile listelor de preturi ale firmei (02.03, V2 3.1; machetele v2-01 si v2-10): ale unei liste sau ale tuturor listelor pentru o varianta
    -- (liniile ei si cele de pe modelul ei) ori un model. @View: 1 in vigoare azi, 2 in vigoare si viitoare, 3 tot istoricul. Cel mult 5.000 de randuri.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @VariantItemId int = (SELECT ItemId FROM core.ItemVariant WHERE Id = @ItemVariantId);
    DECLARE @Like nvarchar(102) = CASE WHEN NULLIF(LTRIM(@Search), N'') IS NULL THEN NULL ELSE N'%' + LTRIM(RTRIM(@Search)) + N'%' END;

    SELECT TOP (5000) x.Id, x.PriceListId, l.Code AS PriceListCode, x.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, i.Id AS ItemId,
           i.Code AS ItemCode, i.Name AS ItemName, x.TargetKind, x.MinQty, x.Price, x.MinPrice, x.ValidFrom, x.ValidTo, x.IsTemporary, x.PriceChangeId,
           c.Number AS PriceChangeNumber, x.ReasonCodeId, rc.Code AS ReasonCode, x.Notes, x.CreatedAt, u.DisplayName AS CreatedByName,
           CAST(CASE WHEN x.ValidFrom <= @Today AND (x.ValidTo IS NULL OR x.ValidTo >= @Today) THEN 1 ELSE 0 END AS bit) AS IsInEffect,
           x.RowVersion
    FROM sales.PriceListLine AS x
    JOIN sales.PriceList AS l ON l.Id = x.PriceListId
    LEFT JOIN core.ItemVariant AS v ON v.Id = x.ItemVariantId
    JOIN core.Item AS i ON i.Id = COALESCE(x.ItemId, v.ItemId)
    LEFT JOIN sales.PriceChange AS c ON c.Id = x.PriceChangeId
    LEFT JOIN sales.ReasonCode AS rc ON rc.Id = x.ReasonCodeId
    LEFT JOIN core.[User] AS u ON u.Id = x.CreatedBy
    WHERE l.CompanyId = @CompanyId
      AND (@PriceListId IS NULL OR x.PriceListId = @PriceListId)
      AND (@ItemVariantId IS NULL OR x.ItemVariantId = @ItemVariantId OR (x.ItemVariantId IS NULL AND x.ItemId = @VariantItemId))
      AND (@ItemId IS NULL OR i.Id = @ItemId)
      AND (@Like IS NULL OR i.Code LIKE @Like OR i.Name LIKE @Like OR v.Code LIKE @Like OR v.Name LIKE @Like)
      AND (@View = 3 OR (x.ValidTo IS NULL OR x.ValidTo >= @Today))
      AND (@View <> 1 OR x.ValidFrom <= @Today)
    ORDER BY l.CodeKey, i.Code, v.Code, x.MinQty, x.ValidFrom, x.IsTemporary;
END;
