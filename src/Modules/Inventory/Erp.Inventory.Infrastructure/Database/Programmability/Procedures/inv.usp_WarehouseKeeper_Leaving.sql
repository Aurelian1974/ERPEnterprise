CREATE OR ALTER PROCEDURE inv.usp_WarehouseKeeper_Leaving
    @CompanyId int,
    @Today     date,
    @Days      int = 10
AS
BEGIN
    -- Gestionarii cu perioada activa azi a caror angajat pleaca din firma in cel mult @Days zile (02.05, S1 3.2; notificarea contabilului de stocuri).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT w.Id AS WarehouseId, w.Code AS WarehouseCode, k.Role, e.Id AS EmployeeId, CONCAT(e.FirstName, N' ', e.LastName) AS EmployeeName, e.LeaveDate
    FROM inv.WarehouseKeeper AS k
    JOIN inv.Warehouse AS w ON w.Id = k.WarehouseId
    JOIN core.Employee AS e ON e.Id = k.EmployeeId
    WHERE w.CompanyId = @CompanyId AND k.ValidFrom <= @Today AND (k.ValidTo IS NULL OR k.ValidTo >= @Today)
      AND e.LeaveDate IS NOT NULL AND e.LeaveDate >= @Today AND e.LeaveDate <= DATEADD(day, @Days, @Today);
END;
