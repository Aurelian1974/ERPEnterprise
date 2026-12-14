CREATE OR ALTER PROCEDURE core.usp_Item_CnCodeSnapshot
    @ItemId    int = NULL,
    @FamilyId  int = NULL,
    @VariantId int = NULL
AS
BEGIN
    -- Codurile NC8 inainte si dupa o comanda care le poate schimba (02.01, 5, CodNcArticolModificat; N5.2): articolele (modelele), cu sau
    -- fara cod, si variantele cu cod propriu (cele fara urmeaza articolul). Filtrul: un articol, articolele unei familii, o varianta sau,
    -- fara niciunul, toate (aplicarea importului anual).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id AS ItemId, CAST(NULL AS int) AS ItemVariantId, i.CnCode
    FROM core.Item AS i
    WHERE @VariantId IS NULL
      AND (@ItemId IS NULL OR i.Id = @ItemId)
      AND (@FamilyId IS NULL OR i.ItemFamilyId = @FamilyId)
      AND (@ItemId IS NOT NULL OR @FamilyId IS NOT NULL OR i.CnCode IS NOT NULL)
    UNION ALL
    SELECT v.ItemId, v.Id, v.CnCode
    FROM core.ItemVariant AS v
    WHERE v.CnCode IS NOT NULL
      AND (@VariantId IS NULL OR v.Id = @VariantId)
      AND (@ItemId IS NULL OR v.ItemId = @ItemId)
      AND @FamilyId IS NULL;
END;
