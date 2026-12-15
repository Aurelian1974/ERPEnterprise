CREATE OR ALTER PROCEDURE fa.usp_AssetTransfer_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Bonul de miscare (ecranul m4-01): antetul cu motivul, predatorul si primitorul; liniile cu locul vechi (la ciorna locul curent din
    -- fa.AssetPlacement, dupa validare cel fixat pe linie) si locul nou, cu primirea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT t.Id, t.TransactionTypeId, tt.Code AS TransactionCode, t.Number, t.DocumentDate, t.ReasonId, r.Code AS ReasonCode, r.Name AS ReasonName,
           t.FromEmployeeId, CASE WHEN fe.Id IS NOT NULL THEN CONCAT(fe.FirstName, N' ', fe.LastName) END AS FromEmployeeName,
           t.ToEmployeeId, CASE WHEN te.Id IS NOT NULL THEN CONCAT(te.FirstName, N' ', te.LastName) END AS ToEmployeeName,
           t.RequiresReceipt, t.Status, t.Notes, t.ValidatedAt, t.ReversalDate, t.ReversalReason, t.CreatedAt, t.CreatedBy, t.RowVersion
    FROM fa.AssetTransfer AS t
    JOIN core.TransactionType AS tt ON tt.Id = t.TransactionTypeId
    LEFT JOIN fa.AssetReason AS r ON r.Id = t.ReasonId
    LEFT JOIN core.Employee AS fe ON fe.Id = t.FromEmployeeId
    LEFT JOIN core.Employee AS te ON te.Id = t.ToEmployeeId
    WHERE t.Id = @Id AND t.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.AssetId, a.InventoryNumber, a.Name AS AssetName, a.Status AS AssetStatus,
           f.LocationId AS FromLocationId, CASE WHEN fl.Id IS NOT NULL THEN CONCAT(fl.Code, N' · ', fl.Name) END AS FromLocationName,
           f.ResponsibleEmployeeId AS FromResponsibleEmployeeId,
           CASE WHEN fr.Id IS NOT NULL THEN CONCAT(fr.FirstName, N' ', fr.LastName) END AS FromResponsibleName,
           f.CostCenterId AS FromCostCenterId, fc.Code AS FromCostCenterCode, f.DepartmentId AS FromDepartmentId,
           l.LocationId, CASE WHEN nl.Id IS NOT NULL THEN CONCAT(nl.Code, N' · ', nl.Name) END AS LocationName,
           l.ResponsibleEmployeeId, CASE WHEN nr.Id IS NOT NULL THEN CONCAT(nr.FirstName, N' ', nr.LastName) END AS ResponsibleName,
           l.CostCenterId, nc.Code AS CostCenterCode, l.DepartmentId, l.ReceivedAt,
           CASE WHEN ru.Id IS NOT NULL THEN ru.UserName END AS ReceivedByName, f.CustodyId AS FromCustodyId, l.CustodyId
    FROM fa.AssetTransferLine AS l
    JOIN fa.AssetTransfer AS t ON t.Id = l.AssetTransferId AND t.CompanyId = @CompanyId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    OUTER APPLY (
        SELECT TOP (1) p.LocationId, p.ResponsibleEmployeeId, p.CostCenterId, p.DepartmentId, p.CustodyId
        FROM fa.AssetPlacement AS p
        WHERE p.AssetId = l.AssetId AND p.ValidTo IS NULL
        ORDER BY p.ValidFrom DESC
    ) AS cur
    CROSS APPLY (
        SELECT CASE WHEN t.Status IN (3, 8) THEN l.FromLocationId ELSE cur.LocationId END AS LocationId,
               CASE WHEN t.Status IN (3, 8) THEN l.FromResponsibleEmployeeId ELSE cur.ResponsibleEmployeeId END AS ResponsibleEmployeeId,
               CASE WHEN t.Status IN (3, 8) THEN l.FromCostCenterId ELSE cur.CostCenterId END AS CostCenterId,
               CASE WHEN t.Status IN (3, 8) THEN l.FromDepartmentId ELSE cur.DepartmentId END AS DepartmentId,
               CASE WHEN t.Status IN (3, 8) THEN l.FromCustodyId ELSE cur.CustodyId END AS CustodyId
    ) AS f
    LEFT JOIN core.Location AS fl ON fl.Id = f.LocationId
    LEFT JOIN core.Employee AS fr ON fr.Id = f.ResponsibleEmployeeId
    LEFT JOIN core.DimensionValue AS fc ON fc.Id = f.CostCenterId
    LEFT JOIN core.Location AS nl ON nl.Id = l.LocationId
    LEFT JOIN core.Employee AS nr ON nr.Id = l.ResponsibleEmployeeId
    LEFT JOIN core.DimensionValue AS nc ON nc.Id = l.CostCenterId
    LEFT JOIN core.[User] AS ru ON ru.Id = l.ReceivedBy
    WHERE l.AssetTransferId = @Id
    ORDER BY l.LineNumber;
END;
