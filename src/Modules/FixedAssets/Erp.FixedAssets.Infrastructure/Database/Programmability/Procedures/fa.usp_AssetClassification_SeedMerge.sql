CREATE OR ALTER PROCEDURE fa.usp_AssetClassification_SeedMerge
    @Rows      fa.AssetClassificationSeedList READONLY,
    @ValidFrom date,
    @Source    nvarchar(100)
AS
BEGIN
    -- Seed-ul catalogului HG 2139/2004 (02.15 M1 3.4; MIG-06): doar insereaza codurile noi, denumirile schimbate de client raman.
    -- Parintele e codul fara ultimul segment (2.2.9 -> 2.2, 2.1.6.1.1.a -> 2.1.6.1.1); grupele (nivelul 1) nu au parinte.
    -- Actualizarile catalogului vin ca seed nou cu ValidFrom propriu; randurile vechi nu se editeaza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO fa.AssetClassification (Code, [Level], Name, MinLifeYears, MaxLifeYears, FiscalCategory, ValidFrom, Source, IsSeed, CreatedBy)
    SELECT r.Code, r.[Level], r.Name, r.MinLifeYears, r.MaxLifeYears, r.FiscalCategory, @ValidFrom, @Source, 1, 1
    FROM @Rows AS r
    WHERE NOT EXISTS (SELECT 1 FROM fa.AssetClassification AS c WHERE c.CodeKey = UPPER(r.Code));

    UPDATE c
    SET ParentId = p.Id
    FROM fa.AssetClassification AS c
    JOIN fa.AssetClassification AS p ON p.CodeKey = UPPER(LEFT(c.Code, LEN(c.Code) - CHARINDEX('.', REVERSE(c.Code))))
    WHERE c.ParentId IS NULL AND c.[Level] > 1 AND CHARINDEX('.', c.Code) > 0;

    IF EXISTS (SELECT 1 FROM fa.AssetClassification WHERE ParentId IS NULL AND [Level] > 1)
        THROW 65013, N'Catalogul HG 2139/2004 are coduri fără părinte.', 1;
END;
