CREATE OR ALTER PROCEDURE fa.usp_Recovery_Confirm
    @CompanyId        int,
    @StockDocumentId  int,
    @StockNumber      nvarchar(40)
AS
BEGIN
    -- Intrarea din recuperari ramasa in asteptare (decizia D2, 02.15 M5.2), validata de gestionar in Stocuri: casarea (IMF-CAS) sau scoaterea din folosinta
    -- care a creat-o primeste numarul NIR-REC, in tranzactia validarii. Fara document al Mijloacelor fixe, nimic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fa.AssetDisposal
    SET RecoveryStockNumber = @StockNumber
    WHERE CompanyId = @CompanyId AND RecoveryStockDocumentId = @StockDocumentId AND RecoveryStockNumber IS NULL;

    UPDATE fa.InUseOperation
    SET RecoveryStockNumber = @StockNumber, ModifiedAt = SYSUTCDATETIME()
    WHERE CompanyId = @CompanyId AND RecoveryStockDocumentId = @StockDocumentId AND RecoveryStockNumber IS NULL;
END;
