CREATE OR ALTER PROCEDURE fa.usp_AssetClassification_List
AS
BEGIN
    -- Catalogul HG 2139/2004 (02.15 M1 3.4, ecranul m1-02), lista plata pentru arbore.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, Code, ParentId, [Level], Name, MinLifeYears, MaxLifeYears, FiscalCategory, IsSelectable, ValidTo
    FROM fa.AssetClassification
    ORDER BY Code;
END;
