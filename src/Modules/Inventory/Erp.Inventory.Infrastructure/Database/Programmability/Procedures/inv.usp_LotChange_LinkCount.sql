CREATE OR ALTER PROCEDURE inv.usp_LotChange_LinkCount
    @CompanyId        int,
    @Id               int,
    @InventoryCountId bigint,
    @UserId           int
AS
BEGIN
    -- Leaga documentul SL al corectiilor de lot de inventarul care l-a creat (02.05, S6 3.9), in tranzactia finalizarii. Inventarul (54018) si
    -- documentul inca nelegat de alt inventar (54001) sunt ale firmei; altfel finalizarea se opreste.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM inv.InventoryCount WHERE Id = @InventoryCountId AND CompanyId = @CompanyId)
        THROW 54018, N'Inventarul nu există în firma curentă.', 1;

    UPDATE inv.LotChange SET InventoryCountId = @InventoryCountId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND CompanyId = @CompanyId AND InventoryCountId IS NULL;
    IF @@ROWCOUNT = 0
        THROW 54001, N'Documentul corecțiilor de lot nu există în firma curentă sau este deja legat de un inventar.', 1;
END;
