CREATE OR ALTER PROCEDURE inv.usp_InventoryCommission_Save
    @CompanyId        int,
    @InventoryCountId bigint,
    @Members          inv.tt_CommissionMember READONLY,
    @UserId           int
AS
BEGIN
    -- Comisia de inventariere (02.05, S6 3.1): presedintele, membrii si gestionarii care asista, pana la pornire. Verificarea completa (presedinte,
    -- membru, gestionar doar cu rolul „asista”) se face si la pornire (54659). Inventarul nu mai e ciorna: 54653.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT Status FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @InventoryCountId AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 54018, N'Inventarul nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 54653, N'Comisia se stabilește înainte de pornirea inventarului.', 1;
    IF EXISTS (SELECT 1 FROM @Members WHERE Role NOT IN (1, 2, 3))
       OR EXISTS (SELECT 1 FROM @Members AS m LEFT JOIN core.Employee AS e ON e.Id = m.EmployeeId AND e.CompanyId = @CompanyId WHERE e.Id IS NULL)
        THROW 54659, N'Membrii comisiei sunt angajați ai firmei, cu rolul președinte, membru sau asistă.', 1;

    DELETE FROM inv.InventoryCommissionMember WHERE InventoryCountId = @InventoryCountId;
    INSERT INTO inv.InventoryCommissionMember (InventoryCountId, EmployeeId, Role)
    SELECT @InventoryCountId, EmployeeId, Role FROM @Members;
    UPDATE inv.InventoryCount SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @InventoryCountId;

    SELECT Id, Number, RowVersion FROM inv.InventoryCount WHERE Id = @InventoryCountId;
END;
