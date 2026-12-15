CREATE OR ALTER PROCEDURE fa.usp_ItemAssetProfile_List
    @CompanyId  int,
    @ItemIds    nvarchar(max) = NULL
AS
BEGIN
    -- Profilurile de imobilizare ale articolelor firmei (02.15 M2.4b, M1 3.11): grupa si clasa propuse; @ItemIds (JSON) restrange la articolele date.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.ItemId, it.Code AS ItemCode, it.Name AS ItemName, p.AssetGroupId, g.Code AS AssetGroupCode, p.ClassificationId, c.Code AS ClassificationCode, p.RowVersion
    FROM fa.ItemAssetProfile AS p
    JOIN core.Item AS it ON it.Id = p.ItemId
    JOIN fa.AssetGroup AS g ON g.Id = p.AssetGroupId
    LEFT JOIN fa.AssetClassification AS c ON c.Id = p.ClassificationId
    WHERE p.CompanyId = @CompanyId
      AND (@ItemIds IS NULL OR p.ItemId IN (SELECT TRY_CAST([value] AS int) FROM OPENJSON(@ItemIds)))
    ORDER BY it.Code;
END;
