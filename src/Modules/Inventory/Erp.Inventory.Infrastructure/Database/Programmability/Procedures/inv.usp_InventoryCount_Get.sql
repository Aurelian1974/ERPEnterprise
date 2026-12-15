CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Fisa inventarului (02.05, S6 3.1; macheta s6-01): antetul, comisia, perimetrul si listele cu progresul lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Uid, c.Number, c.WarehouseId, w.Code AS WarehouseCode, w.Name AS WarehouseName, w.DimensionValueId AS WarehouseDimensionId, c.DepotId,
        c.CountType, c.ScopeKind, c.FreezeMode, c.IsBlind, c.DecisionNo, c.DecisionDate, c.HandoverId, c.PreviousCountId, c.ReferenceAt, c.Status,
        c.StartedAt, c.CountingClosedAt, c.StartDeclaration, c.Notes, c.DecisionFileId, c.MinutesFileId, c.DifferenceNumber, c.AccountingDate, c.FinalizedAt,
        c.RowVersion
    FROM inv.InventoryCount AS c
    JOIN inv.Warehouse AS w ON w.Id = c.WarehouseId
    WHERE c.Id = @Id AND c.CompanyId = @CompanyId;

    SELECT m.EmployeeId, CONCAT(e.FirstName, N' ', e.LastName) AS Name, m.Role
    FROM inv.InventoryCommissionMember AS m
    JOIN inv.InventoryCount AS c ON c.Id = m.InventoryCountId AND c.CompanyId = @CompanyId
    JOIN core.Employee AS e ON e.Id = m.EmployeeId
    WHERE m.InventoryCountId = @Id
    ORDER BY m.Role, e.LastName;

    SELECT s.ItemGroupId, g.Name AS ItemGroupName, s.ItemVariantId, v.Code AS VariantCode, s.BinPrefix
    FROM inv.InventoryCountScope AS s
    JOIN inv.InventoryCount AS c ON c.Id = s.InventoryCountId AND c.CompanyId = @CompanyId
    LEFT JOIN core.ItemGroup AS g ON g.Id = s.ItemGroupId
    LEFT JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId
    WHERE s.InventoryCountId = @Id
    ORDER BY s.Id;

    SELECT l.Id, l.ListNo, l.Name, l.Team, l.Status,
        (SELECT COUNT(*) FROM inv.InventorySnapshot AS s WHERE s.InventoryListId = l.Id) AS BookKeys,
        (SELECT COUNT(*) FROM inv.InventorySnapshot AS s WHERE s.InventoryListId = l.Id
            AND EXISTS (SELECT 1 FROM inv.InventoryCountLine AS x WHERE x.InventoryCountId = l.InventoryCountId AND x.Round = 1 AND x.ItemVariantId = s.ItemVariantId
                        AND x.LotKey = s.LotKey AND x.SerialKey = s.SerialKey AND x.BinKey = s.BinKey AND x.NewLotKey = N'|')) AS CountedKeys,
        (SELECT COUNT(*) FROM inv.InventoryCountLine AS x WHERE x.InventoryListId = l.Id) AS Scans
    FROM inv.InventoryList AS l
    JOIN inv.InventoryCount AS c ON c.Id = l.InventoryCountId AND c.CompanyId = @CompanyId
    WHERE l.InventoryCountId = @Id
    ORDER BY l.ListNo;
END;
