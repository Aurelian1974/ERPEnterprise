CREATE OR ALTER PROCEDURE fa.usp_AssetThreshold_Context
    @CompanyId    int,
    @Date         date,
    @AssetGroupId int = NULL,
    @ItemId       int = NULL
AS
BEGIN
    -- Datele propunerii de incadrare (02.15 M1 3.10, IAssetThresholdPolicy): pragul in vigoare la data documentului, politica firmei si grupa propusa. Fara grupa
    -- data, grupa si clasa vin din profilul de imobilizare al articolului (fa.ItemAssetProfile, M2.4b); clasa profilului are intaietate fata de cea a grupei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ProfileClassificationId int;
    IF @AssetGroupId IS NULL AND @ItemId IS NOT NULL
        SELECT @AssetGroupId = p.AssetGroupId, @ProfileClassificationId = p.ClassificationId
        FROM fa.ItemAssetProfile AS p
        WHERE p.CompanyId = @CompanyId AND p.ItemId = @ItemId;

    SELECT (SELECT TOP (1) t.Amount
            FROM fa.AssetThreshold AS t
            WHERE t.CompanyId = @CompanyId AND t.ValidFrom <= @Date
            ORDER BY t.ValidFrom DESC) AS Threshold,
           s.BelowThresholdPolicy,
           g.Id AS AssetGroupId, g.Nature, g.AllowBelowThreshold, g.MinCapitalizationAmount,
           COALESCE(@ProfileClassificationId, g.DefaultClassificationId) AS DefaultClassificationId
    FROM (SELECT @CompanyId AS CompanyId) AS c
    LEFT JOIN fa.FixedAssetSettings AS s ON s.CompanyId = c.CompanyId
    LEFT JOIN fa.AssetGroup AS g ON g.Id = @AssetGroupId AND g.CompanyId = c.CompanyId AND g.IsActive = 1;
END;
