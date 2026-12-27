CREATE OR ALTER PROCEDURE core.usp_ItemGroupPalette_Save
    @ItemGroupId int,
    @ValueIds    core.IdList READONLY,
    @UserId      int
AS
BEGIN
    -- Inlocuieste paleta grupei de articole (02.01, 3.3.1) cu valorile date, din orice lista. O valoare nou pusa trebuie sa fie activa;
    -- cea dezactivata dupa ce a intrat in paleta poate ramane in ea (ecranul nu o arata, iar modelele noi nu o primesc).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.ItemGroup WHERE Id = @ItemGroupId)
        THROW 50027, N'Grupa de articole nu există.', 1;
    IF EXISTS (SELECT 1 FROM @ValueIds AS x WHERE NOT EXISTS (SELECT 1 FROM core.ValueListValue AS v WHERE v.Id = x.Id AND v.IsActive = 1)
               AND NOT EXISTS (SELECT 1 FROM core.ItemGroupDefaultValue AS d WHERE d.ItemGroupId = @ItemGroupId AND d.ValueId = x.Id))
        THROW 50021, N'O valoare din paletă nu există sau este inactivă.', 1;

    DELETE FROM core.ItemGroupDefaultValue WHERE ItemGroupId = @ItemGroupId;
    INSERT INTO core.ItemGroupDefaultValue (ItemGroupId, ValueId) SELECT @ItemGroupId, Id FROM @ValueIds;
    SELECT COUNT(*) AS Total FROM core.ItemGroupDefaultValue WHERE ItemGroupId = @ItemGroupId;
END;
