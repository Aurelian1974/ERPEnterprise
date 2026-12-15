CREATE OR ALTER PROCEDURE fa.usp_AssetCatalog_Get
    @CompanyId        int = NULL,
    @ActiveOnly       bit = 1,
    @ClassificationId int = NULL
AS
BEGIN
    -- Grupele firmei si o clasa din catalogul HG 2139 pentru alte module (02.15 M1 6, IAssetCatalogQueries).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT g.Id, g.Code, g.Name, g.Nature, g.AssetAccountCode, g.DepreciationAccountCode, g.DefaultClassificationId, g.IsActive
    FROM fa.AssetGroup AS g
    WHERE g.CompanyId = @CompanyId AND (@ActiveOnly = 0 OR g.IsActive = 1)
    ORDER BY g.Code;

    SELECT c.Id, c.Code, c.Name, c.MinLifeYears, c.MaxLifeYears, c.FiscalCategory, c.IsSelectable, c.ValidTo
    FROM fa.AssetClassification AS c
    WHERE c.Id = @ClassificationId;
END;
