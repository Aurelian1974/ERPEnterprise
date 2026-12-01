CREATE OR ALTER PROCEDURE inv.usp_InventoryList_Close
    @CompanyId        int,
    @InventoryCountId bigint,
    @ListNo           int,
    @Reopen           bit = 0,
    @UserId           int
AS
BEGIN
    -- Echipa inchide (sau comisia redeschide, pentru renumarare) o lista de numarare (02.05, S6 3.2, 6). Inventarul nu e in numarare: 54653.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM inv.InventoryCount WHERE Id = @InventoryCountId AND CompanyId = @CompanyId AND Status = 2)
        THROW 54653, N'Listele se închid doar în timpul numărării.', 1;

    UPDATE inv.InventoryList
    SET Status = CASE WHEN @Reopen = 1 THEN 1 ELSE 2 END, ClosedAt = CASE WHEN @Reopen = 1 THEN NULL ELSE SYSUTCDATETIME() END,
        ClosedBy = CASE WHEN @Reopen = 1 THEN NULL ELSE @UserId END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE InventoryCountId = @InventoryCountId AND ListNo = @ListNo;
    IF @@ROWCOUNT = 0
        THROW 54018, N'Lista de numărare nu există în acest inventar.', 1;

    SELECT Id, ListNo, Status FROM inv.InventoryList WHERE InventoryCountId = @InventoryCountId AND ListNo = @ListNo;
END;
