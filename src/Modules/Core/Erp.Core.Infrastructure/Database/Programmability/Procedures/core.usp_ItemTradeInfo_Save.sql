CREATE OR ALTER PROCEDURE core.usp_ItemTradeInfo_Save
    @ItemId              int,
    @CountryOfOriginCode char(2) = NULL,
    @RowVersion          binary(8) = NULL,
    @UserId              int
AS
BEGIN
    -- Datele de comert exterior ale articolului (A6 3.6): tara de origine. Creeaza inregistrarea la prima salvare; la modificare cere versiunea (50075).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Item WHERE Id = @ItemId)
        THROW 50027, N'Articolul nu există.', 1;
    IF @CountryOfOriginCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Country WHERE Code = @CountryOfOriginCode)
        THROW 50021, N'Țara de origine nu există.', 1;

    IF NOT EXISTS (SELECT 1 FROM core.ItemTradeInfo WITH (UPDLOCK, HOLDLOCK) WHERE ItemId = @ItemId)
        INSERT INTO core.ItemTradeInfo (ItemId, CountryOfOriginCode, ModifiedBy) VALUES (@ItemId, @CountryOfOriginCode, @UserId);
    ELSE
    BEGIN
        UPDATE core.ItemTradeInfo
        SET CountryOfOriginCode = @CountryOfOriginCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE ItemId = @ItemId AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 50075, N'Datele de comerț exterior au fost modificate de alt utilizator; reîncărcați datele.', 1;
    END;

    SELECT ItemId AS Id, RowVersion FROM core.ItemTradeInfo WHERE ItemId = @ItemId;
END;
