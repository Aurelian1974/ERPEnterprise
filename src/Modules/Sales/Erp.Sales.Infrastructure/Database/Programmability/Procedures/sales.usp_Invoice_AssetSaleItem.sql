CREATE OR ALTER PROCEDURE sales.usp_Invoice_AssetSaleItem
AS
BEGIN
    -- Articolul tehnic al liniei FV-MF (02.03 V1, precizarile din 02.15; pasul M5.3): varianta activa MF-VANZARE, UM de baza si cota implicita.
    -- Nimic daca lipseste (seed-ul Nucleului 51_TechnicalItems il creeaza).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1) v.Id AS VariantId, i.BaseUomId AS UomId, i.DefaultVatRateId AS VatRateId
    FROM core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId
    WHERE i.CodeKey = N'MF-VANZARE' AND v.IsActive = 1 AND i.IsActive = 1 AND i.IsStockable = 0
    ORDER BY v.Id;
END;
