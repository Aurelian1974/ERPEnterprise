CREATE OR ALTER PROCEDURE sales.usp_PriceChange_Save
    @CompanyId         int,
    @Id                int = NULL,
    @Number            nvarchar(40) = NULL,
    @PriceListId       int,
    @Name              nvarchar(150),
    @EffectiveFrom     date,
    @EffectiveTo       date = NULL,
    @Method            tinyint,
    @Value             decimal(19,6) = NULL,
    @SourcePriceListId int = NULL,
    @RoundingRuleId    int = NULL,
    @FilterItemGroupId int = NULL,
    @FilterItemId      int = NULL,
    @Notes             nvarchar(500) = NULL,
    @Lines             sales.PriceChangeLineList READONLY,
    @Today             date,
    @RowVersion        binary(8) = NULL,
    @UserId            int
AS
BEGIN
    -- O modificare de pret in ciorna (02.03, V2 3.3), cu randurile ei (inlocuite la fiecare salvare). Numarul (seria MPV) vine de la aplicatie la prima
    -- salvare; cine o creeaza e cel care o pregateste. Data de intrare in vigoare: azi sau mai tarziu (52108); doar ciorna se modifica (52108).
    -- Lista si lista sursa ale firmei, active (52018); sursa are aceeasi moneda si baza de TVA (52103). Randurile: exact o tinta (52104), fara dubluri pe
    -- tinta si prag (52101), preturi nenegative (52019), fara praguri pe lista cu amanuntul (52107). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @EffectiveFrom IS NULL OR @EffectiveFrom < @Today
        THROW 52108, N'Modificarea intră în vigoare azi sau mai târziu, niciodată în trecut.', 1;
    IF (@EffectiveTo IS NOT NULL AND @EffectiveTo < @EffectiveFrom) OR ISNULL(@Method, 0) NOT BETWEEN 1 AND 4 OR (@Method <> 3 AND @Value IS NULL)
       OR (@Method = 4 AND @SourcePriceListId IS NULL) OR (@Method <> 4 AND @SourcePriceListId IS NOT NULL)
        THROW 52019, N'Modificarea nu e validă: metoda, valoarea, lista sursă (doar la copiere) și perioada.', 1;

    DECLARE @Kind tinyint, @Currency char(3), @Vat bit, @Active bit;
    SELECT @Kind = Kind, @Currency = CurrencyCode, @Vat = PricesIncludeVat, @Active = IsActive FROM sales.PriceList WHERE Id = @PriceListId AND CompanyId = @CompanyId;
    IF @Kind IS NULL OR @Active = 0
        THROW 52018, N'Lista de prețuri nu există în firmă sau este inactivă.', 1;
    IF @SourcePriceListId IS NOT NULL
    BEGIN
        IF @SourcePriceListId = @PriceListId OR NOT EXISTS (SELECT 1 FROM sales.PriceList WHERE Id = @SourcePriceListId AND CompanyId = @CompanyId)
            THROW 52018, N'Lista sursă nu există în firmă sau e chiar lista modificată.', 1;
        IF NOT EXISTS (SELECT 1 FROM sales.PriceList WHERE Id = @SourcePriceListId AND CurrencyCode = @Currency AND PricesIncludeVat = @Vat)
            THROW 52103, N'Lista sursă trebuie să aibă aceeași monedă și aceeași bază de TVA.', 1;
    END;
    IF @RoundingRuleId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.PriceRoundingRule WHERE Id = @RoundingRuleId AND IsActive = 1)
        THROW 52018, N'Regula de rotunjire nu există sau este inactivă.', 1;
    IF @FilterItemGroupId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ItemGroup WHERE Id = @FilterItemGroupId)
        THROW 52018, N'Grupa de articole nu există.', 1;
    IF @FilterItemId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Item WHERE Id = @FilterItemId)
        THROW 52018, N'Articolul nu există.', 1;

    IF EXISTS (SELECT 1 FROM @Lines WHERE (ItemVariantId IS NULL AND ItemId IS NULL) OR (ItemVariantId IS NOT NULL AND ItemId IS NOT NULL))
        THROW 52104, N'Fiecare rând are exact o țintă: o variantă sau un model.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE (l.ItemVariantId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ItemVariant WHERE Id = l.ItemVariantId))
                                           OR (l.ItemId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Item WHERE Id = l.ItemId)))
        THROW 52018, N'Un rând are o variantă sau un model care nu există.', 1;
    IF EXISTS (SELECT 1 FROM @Lines WHERE MinQty < 0 OR NewPrice < 0 OR MinPrice < 0)
        THROW 52019, N'Prețurile și pragurile nu sunt negative.', 1;
    IF @Kind = 2 AND EXISTS (SELECT 1 FROM @Lines WHERE MinQty > 0)
        THROW 52107, N'Lista cu amănuntul nu are praguri de cantitate.', 1;
    IF EXISTS (SELECT 1 FROM @Lines GROUP BY ISNULL(ItemVariantId, 0), ISNULL(ItemId, 0), MinQty HAVING COUNT(*) > 1)
        THROW 52101, N'Același articol și același prag apar de două ori în modificare.', 1;

    BEGIN TRANSACTION;

    IF @Id IS NULL
    BEGIN
        IF NULLIF(@Number, N'') IS NULL
            THROW 52019, N'Lipsește numărul modificării.', 1;
        INSERT INTO sales.PriceChange (CompanyId, Number, PriceListId, Name, EffectiveFrom, EffectiveTo, Method, Value, SourcePriceListId, RoundingRuleId,
            FilterItemGroupId, FilterItemId, PreparedBy, Notes, CreatedBy)
        VALUES (@CompanyId, @Number, @PriceListId, @Name, @EffectiveFrom, @EffectiveTo, @Method, @Value, @SourcePriceListId, @RoundingRuleId,
            @FilterItemGroupId, @FilterItemId, @UserId, @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint = (SELECT Status FROM sales.PriceChange WITH (UPDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @Status IS NULL
            THROW 52020, N'Modificarea de preț nu există în firmă.', 1;
        IF @Status <> 1
            THROW 52108, N'Doar o modificare în ciornă se mai schimbă.', 1;

        UPDATE sales.PriceChange
        SET PriceListId = @PriceListId, Name = @Name, EffectiveFrom = @EffectiveFrom, EffectiveTo = @EffectiveTo, Method = @Method, Value = @Value,
            SourcePriceListId = @SourcePriceListId, RoundingRuleId = @RoundingRuleId, FilterItemGroupId = @FilterItemGroupId, FilterItemId = @FilterItemId,
            Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 52017, N'Modificarea de preț a fost schimbată de alt utilizator; reîncărcați datele.', 1;

        DELETE FROM sales.PriceChangeLine WHERE PriceChangeId = @Id;
    END;

    INSERT INTO sales.PriceChangeLine (PriceChangeId, ItemVariantId, ItemId, MinQty, OldPrice, CalculatedPrice, NewPrice, MinPrice, UnitCostRon, IsExcluded)
    SELECT @Id, ItemVariantId, ItemId, MinQty, OldPrice, CalculatedPrice, NewPrice, MinPrice, UnitCostRon, IsExcluded FROM @Lines;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM sales.PriceChange WHERE Id = @Id;
END;
