CREATE OR ALTER PROCEDURE fa.usp_AssetSale_Transaction
    @CompanyId  int
AS
BEGIN
    -- Tranzactia iesirii prin vanzare a facturii FV-MF (02.15 M5 3.2, pasul M5.3): comportamentul Disposal.Sale (IMF-VZ), activa, a firmei sau comuna,
    -- cea a firmei inaintea celei comune. Nu depinde de drepturile operatorului de facturare: iesirea e efectul validarii facturii. Nimic daca lipseste.
    SET NOCOUNT ON;

    SELECT TOP (1) Id
    FROM core.TransactionType
    WHERE DocumentType = 'FixedAssets.AssetDisposal' AND Behavior = 'Disposal.Sale' AND IsActive = 1 AND (CompanyId IS NULL OR CompanyId = @CompanyId)
    ORDER BY CompanyKey DESC, Id;
END;
