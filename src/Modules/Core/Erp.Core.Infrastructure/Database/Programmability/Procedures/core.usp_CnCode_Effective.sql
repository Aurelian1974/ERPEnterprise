CREATE OR ALTER PROCEDURE core.usp_CnCode_Effective
    @VariantIds core.IdList READONLY
AS
BEGIN
    -- Codul NC8 efectiv al variantelor (02.04 A6 3.6): codul variantei, altfel al articolului; IsValid = cod NC8 in vigoare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT v.Id AS VariantId, CAST(COALESCE(v.CnCode, i.CnCode) AS varchar(10)) AS CnCode,
           CAST(CASE WHEN c.[Key] IS NOT NULL THEN 1 ELSE 0 END AS bit) AS IsValid, c.SupplementaryUom
    FROM @VariantIds AS ids
    JOIN core.ItemVariant AS v ON v.Id = ids.Id
    JOIN core.Item AS i ON i.Id = v.ItemId
    LEFT JOIN core.CnCode AS c ON c.Code = COALESCE(v.CnCode, i.CnCode) AND c.Kind = 5 AND c.ValidTo IS NULL;
END;
