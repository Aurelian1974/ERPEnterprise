CREATE OR ALTER PROCEDURE fa.usp_AssetThreshold_Context
    @CompanyId    int,
    @Date         date,
    @AssetGroupId int = NULL
AS
BEGIN
    -- Datele propunerii de incadrare (02.15 M1 3.10, IAssetThresholdPolicy): pragul in vigoare la data documentului, politica firmei si grupa propusa.
    SET NOCOUNT ON;

    SELECT (SELECT TOP (1) t.Amount
            FROM fa.AssetThreshold AS t
            WHERE t.CompanyId = @CompanyId AND t.ValidFrom <= @Date
            ORDER BY t.ValidFrom DESC) AS Threshold,
           s.BelowThresholdPolicy,
           g.Id AS AssetGroupId, g.Nature, g.AllowBelowThreshold, g.MinCapitalizationAmount, g.DefaultClassificationId
    FROM (SELECT @CompanyId AS CompanyId) AS c
    LEFT JOIN fa.FixedAssetSettings AS s ON s.CompanyId = c.CompanyId
    LEFT JOIN fa.AssetGroup AS g ON g.Id = @AssetGroupId AND g.CompanyId = c.CompanyId AND g.IsActive = 1;
END;
