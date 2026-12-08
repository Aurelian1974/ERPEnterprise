CREATE OR ALTER PROCEDURE purch.usp_ItemPurchaseSettings_Save
    @ItemId          int,
    @InvoiceLineKind tinyint = NULL,
    @RowVersion      binary(8) = NULL,
    @UserId          int
AS
BEGIN
    -- Marcajul de achizitie al articolului (A5 regula 3, A6 4.3): 3 cost de achizitie, 6 taxe vamale refacturate, NULL = serviciu obisnuit (randul se sterge).
    -- Doar articolele nestocabile se marcheaza (53016); articolul trebuie sa existe (53017). RowVersion NULL = fara rand inca; altfel versiunea curenta (53014).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @IsStockable bit, @Current binary(8);
    SELECT @IsStockable = i.IsStockable FROM core.Item AS i WHERE i.Id = @ItemId;
    IF @IsStockable IS NULL
        THROW 53017, N'Articolul nu există.', 1;
    IF @InvoiceLineKind IS NOT NULL AND @InvoiceLineKind NOT IN (3, 6)
        THROW 53016, N'Felul liniei poate fi doar cost de achiziție sau taxe vamale refacturate.', 1;
    IF @InvoiceLineKind IS NOT NULL AND @IsStockable = 1
        THROW 53016, N'Doar serviciile nestocabile se marchează drept cost de achiziție sau taxe refacturate.', 1;

    SELECT @Current = s.RowVersion FROM purch.ItemPurchaseSettings AS s WITH (UPDLOCK, HOLDLOCK) WHERE s.ItemId = @ItemId;
    IF (@Current IS NULL AND @RowVersion IS NOT NULL) OR (@Current IS NOT NULL AND (@RowVersion IS NULL OR @RowVersion <> @Current))
        THROW 53014, N'Marcajul articolului a fost modificat între timp; reîncărcați fișa.', 1;

    IF @InvoiceLineKind IS NULL
        DELETE FROM purch.ItemPurchaseSettings WHERE ItemId = @ItemId;
    ELSE IF @Current IS NULL
        INSERT INTO purch.ItemPurchaseSettings (ItemId, InvoiceLineKind, CreatedBy) VALUES (@ItemId, @InvoiceLineKind, @UserId);
    ELSE
        UPDATE purch.ItemPurchaseSettings SET InvoiceLineKind = @InvoiceLineKind, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE ItemId = @ItemId;
END;
