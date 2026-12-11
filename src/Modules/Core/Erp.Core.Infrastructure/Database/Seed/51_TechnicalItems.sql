-- Articolele tehnice livrate (02.01 3.3), doar daca lipsesc (MIG-06): MF-VANZARE, articolul nestocabil al liniei facturii FV-MF de vanzare a mijloacelor
-- fixe (02.03 V1, precizarile din 02.15; 02.15 M5 3.2, pasul M5.3). Felul 8 (mijloc fix), setul BUC, cota standard S21; denumirea liniei e a fisei.
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF NOT EXISTS (SELECT 1 FROM core.Item WHERE CodeKey = N'MF-VANZARE')
BEGIN
    DECLARE @Set int = (SELECT Id FROM core.UomSet WHERE Code = N'BUC');
    DECLARE @Uom int = (SELECT l.UomId FROM core.UomSetLine AS l WHERE l.UomSetId = @Set AND l.IsBase = 1);
    DECLARE @Vat int = (SELECT Id FROM core.VatRate WHERE Code = N'S21');
    IF @Set IS NOT NULL AND @Uom IS NOT NULL AND @Vat IS NOT NULL
    BEGIN
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (N'MF-VANZARE', N'Vânzare mijloc fix', 8, @Set, @Uom, @Vat, 0, 1);
        DECLARE @Item int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
        INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@Item, N'MF-VANZARE', N'Vânzare mijloc fix', 1);
    END;
END;
