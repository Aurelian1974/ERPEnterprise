CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_RequestRecount
    @CompanyId        int,
    @InventoryCountId bigint,
    @ItemVariantId    int,
    @LotId            int = NULL,
    @SerialId         int = NULL,
    @BinCode          nvarchar(40) = NULL,
    @ListNo           int = NULL,
    @Round            tinyint,
    @Reason           nvarchar(400) = NULL,
    @UserId           int
AS
BEGIN
    -- Renumararea ceruta de comisie (02.05, S6 3.3): o cheie (articolul, lotul, seria, celula) sau, cu @ListNo, toate cheile listei, in runda 2 sau
    -- 3. Idempotenta. Inventarul nu e in numarare: 54653.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM inv.InventoryCount WHERE Id = @InventoryCountId AND CompanyId = @CompanyId AND Status = 2)
        THROW 54653, N'Renumărarea se cere doar în timpul numărării.', 1;
    IF @Round NOT IN (2, 3)
        THROW 54104, N'Renumărarea e runda 2 sau 3.', 1;

    INSERT INTO inv.InventoryRecountRequest (InventoryCountId, ItemVariantId, LotKey, SerialKey, BinKey, Round, Reason, CreatedBy)
    SELECT @InventoryCountId, k.ItemVariantId, k.LotKey, k.SerialKey, k.BinKey, @Round, @Reason, @UserId
    FROM inv.ufn_InventoryCountKeys(@InventoryCountId) AS k
    WHERE ((@ListNo IS NULL AND k.ItemVariantId = @ItemVariantId AND k.LotKey = ISNULL(@LotId, 0) AND k.SerialKey = ISNULL(@SerialId, 0)
            AND k.BinKey = ISNULL(@BinCode, N''))
           OR (@ListNo IS NOT NULL AND k.InventoryListId = (SELECT Id FROM inv.InventoryList WHERE InventoryCountId = @InventoryCountId AND ListNo = @ListNo)))
      AND k.NewLotKey = N'|'
      AND NOT EXISTS (SELECT 1 FROM inv.InventoryRecountRequest AS q WHERE q.InventoryCountId = @InventoryCountId AND q.ItemVariantId = k.ItemVariantId
                      AND q.LotKey = k.LotKey AND q.SerialKey = k.SerialKey AND q.BinKey = k.BinKey AND q.Round = @Round);

    SELECT @@ROWCOUNT AS Requested;
END;
