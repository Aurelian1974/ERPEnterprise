CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_SetRecovery
    @CompanyId        int,
    @Id               bigint,
    @StockDocumentId  int = NULL,
    @StockNumber      nvarchar(40) = NULL
AS
BEGIN
    -- Intrarea NIR-REC a materialelor recuperate (02.15 M5 3.3, pasul M5.2), creata de Stocuri in tranzactia validarii casarii; la stornare ramane
    -- legatura spre intrarea stornata. Numai pe o iesire validata (65405). Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fa.AssetDisposal
    SET RecoveryStockDocumentId = @StockDocumentId, RecoveryStockNumber = @StockNumber
    WHERE Id = @Id AND CompanyId = @CompanyId AND Status = 3;
    IF @@ROWCOUNT = 0
        THROW 65405, N'Intrarea materialelor recuperate se leagă numai de o casare validată.', 1;

    SELECT RowVersion FROM fa.AssetDisposal WHERE Id = @Id;
END;
