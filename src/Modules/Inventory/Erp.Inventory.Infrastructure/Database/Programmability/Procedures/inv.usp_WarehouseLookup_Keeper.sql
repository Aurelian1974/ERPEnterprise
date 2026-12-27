CREATE OR ALTER PROCEDURE inv.usp_WarehouseLookup_Keeper
    @CompanyId   int,
    @WarehouseId int,
    @OnDate      date
AS
BEGIN
    -- Gestionarul titular al gestiunii firmei la o data (IWarehouseLookup, S1 6), pentru documentele tiparite si notificari; niciun rand fara titular
    -- sau pentru gestiunea altei firme. Cifrele (SP-29): gestionarul (Role) 1 titular.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1) k.EmployeeId
    FROM inv.WarehouseKeeper AS k JOIN inv.Warehouse AS w ON w.Id = k.WarehouseId AND w.CompanyId = @CompanyId
    WHERE k.WarehouseId = @WarehouseId AND k.Role = 1 AND k.ValidFrom <= @OnDate AND (k.ValidTo IS NULL OR k.ValidTo >= @OnDate)
    ORDER BY k.ValidFrom DESC;
END;
