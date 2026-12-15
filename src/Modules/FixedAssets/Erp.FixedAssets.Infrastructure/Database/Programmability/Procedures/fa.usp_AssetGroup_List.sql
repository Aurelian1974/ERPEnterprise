CREATE OR ALTER PROCEDURE fa.usp_AssetGroup_List
    @CompanyId int
AS
BEGIN
    -- Lista grupelor firmei (02.15 M1 3.5, ecranul m1-03), cu clasa si regimul fiscal propus.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT g.Id, g.Code, g.Name, g.Nature, g.AssetAccountCode, g.DepreciationAccountCode, c.Code AS ClassificationCode, p.Code AS TaxProfileCode,
           b.DefaultLifeMonths AS TaxLifeMonths, g.IsActive
    FROM fa.AssetGroup AS g
    LEFT JOIN fa.AssetClassification AS c ON c.Id = g.DefaultClassificationId
    LEFT JOIN fa.AssetGroupBook AS b ON b.AssetGroupId = g.Id AND b.BookCode = 'TAX'
    LEFT JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
    WHERE g.CompanyId = @CompanyId
    ORDER BY g.Code;
END;
