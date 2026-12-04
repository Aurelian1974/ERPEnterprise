CREATE OR ALTER PROCEDURE sales.usp_PriceList_Assign
    @CompanyId       int,
    @PartnerId       int = NULL,
    @CustomerGroupId int = NULL,
    @PriceListId     int = NULL,
    @UserId          int
AS
BEGIN
    -- Lista de preturi a unui client (in conditiile lui din firma) sau a unei grupe comerciale (02.03, V2 3.1, regula 1); NULL = fara lista.
    -- Lista e de vanzare, a firmei, activa si nu e lista proprie a unui client (52120). Grupele sunt ale instalarii: lista grupei se foloseste doar
    -- in firma ei. Clientul fara conditii in firma: 52020 (se salveaza intai conditiile).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF (@PartnerId IS NULL AND @CustomerGroupId IS NULL) OR (@PartnerId IS NOT NULL AND @CustomerGroupId IS NOT NULL)
        THROW 52019, N'Lista se atribuie unui client sau unei grupe.', 1;

    IF @PriceListId IS NOT NULL
    BEGIN
        DECLARE @Kind tinyint, @ListPartner int, @Active bit;
        SELECT @Kind = Kind, @ListPartner = PartnerId, @Active = IsActive FROM sales.PriceList WHERE Id = @PriceListId AND CompanyId = @CompanyId;
        IF @Kind IS NULL OR @Active = 0
            THROW 52018, N'Lista de prețuri nu există în firmă sau este inactivă.', 1;
        IF @Kind <> 1
            THROW 52018, N'Clienții și grupele primesc o listă de vânzare, nu una cu amănuntul.', 1;
        IF @ListPartner IS NOT NULL
            THROW 52120, N'Lista proprie a unui client nu se atribuie; ea se aplică singură clientului ei.', 1;
    END;

    IF @PartnerId IS NOT NULL
    BEGIN
        UPDATE sales.CustomerTerms SET PriceListId = @PriceListId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId;
        IF @@ROWCOUNT = 0
            THROW 52020, N'Clientul nu are condiții în firmă; salvați întâi condițiile lui.', 1;
        SELECT Id, RowVersion FROM sales.CustomerTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId;
    END
    ELSE
    BEGIN
        UPDATE sales.CustomerGroup SET PriceListId = @PriceListId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @CustomerGroupId;
        IF @@ROWCOUNT = 0
            THROW 52020, N'Grupa comercială nu există.', 1;
        SELECT Id, RowVersion FROM sales.CustomerGroup WHERE Id = @CustomerGroupId;
    END;
END;
