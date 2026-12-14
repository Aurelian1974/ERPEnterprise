CREATE OR ALTER PROCEDURE core.usp_Item_EventSnapshot
    @ItemId int
AS
BEGIN
    -- Continutul evenimentului ArticolModificat (02.01, 5; N5.1): articolul (modelul) cu familia, UM de baza si cota TVA implicita, citite
    -- in tranzactia comenzii care l-a schimbat (salvarea, importul, familia, modelul de variante).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Coloanele in ordinea constructorului ArticolModificat.
    SELECT i.Id AS ItemId, i.Code, i.Name, i.ItemType, u.Code AS BaseUomCode, v.Code AS VatRateCode, i.DepositItemId, i.IsActive, i.ItemFamilyId
    FROM core.Item AS i
    JOIN core.UomSetLine AS l ON l.UomSetId = i.UomSetId AND l.IsBase = 1
    JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    JOIN core.VatRate AS v ON v.Id = i.DefaultVatRateId
    WHERE i.Id = @ItemId;
END;
