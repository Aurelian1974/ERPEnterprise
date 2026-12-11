CREATE OR ALTER PROCEDURE fa.usp_InUseOperation_SetRecovery
    @CompanyId        int,
    @Id               bigint,
    @StockDocumentId  int = NULL,
    @StockNumber      nvarchar(30) = NULL
AS
BEGIN
    -- Intrarea NIR-REC a materialelor recuperate la casarea obiectelor de inventar (02.15 M6 3.3; pasul M6.3), creata de Stocuri in aceeasi tranzactie.
    -- Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fa.InUseOperation
    SET RecoveryStockDocumentId = @StockDocumentId, RecoveryStockNumber = @StockNumber, ModifiedAt = SYSUTCDATETIME()
    WHERE Id = @Id AND CompanyId = @CompanyId AND Kind = 3;
    IF @@ROWCOUNT = 0
        THROW 65015, N'Casarea nu există în firma curentă.', 1;

    SELECT RowVersion FROM fa.InUseOperation WHERE Id = @Id;
END;
