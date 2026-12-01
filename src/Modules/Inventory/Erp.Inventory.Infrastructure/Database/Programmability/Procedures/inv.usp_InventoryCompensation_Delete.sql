CREATE OR ALTER PROCEDURE inv.usp_InventoryCompensation_Delete
    @CompanyId        int,
    @InventoryCountId bigint,
    @Id               int,
    @UserId           int
AS
BEGIN
    -- Renuntarea la o pereche minus ↔ plus (02.05, S6 3.6), cu imputarea diferentei ei de valoare. Inventarul nu e cu numararea inchisa: 54653.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @CountId bigint, @Status tinyint;
    SELECT @CountId = c.Id, @Status = c.Status
    FROM inv.InventoryCompensation AS x JOIN inv.InventoryCount AS c WITH (UPDLOCK, ROWLOCK) ON c.Id = x.InventoryCountId
    WHERE x.Id = @Id AND x.InventoryCountId = @InventoryCountId AND c.CompanyId = @CompanyId;
    IF @CountId IS NULL
        THROW 54018, N'Perechea nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 54653, N'Cauzele se stabilesc după închiderea numărării și înainte de încheierea stabilirii.', 1;

    DELETE FROM inv.InventoryCompensation WHERE Id = @Id;
    EXEC inv.usp_InventoryDifference_SyncPairs @InventoryCountId = @CountId, @UserId = @UserId;

    SELECT @CountId AS InventoryCountId;
END;
