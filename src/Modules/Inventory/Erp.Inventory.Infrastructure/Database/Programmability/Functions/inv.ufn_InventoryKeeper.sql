CREATE OR ALTER FUNCTION inv.ufn_InventoryKeeper (@InventoryCountId bigint)
RETURNS TABLE
AS
RETURN
    -- Gestionarul raspunzator de diferentele unui inventar (02.05, S6 3.6–3.8): la inventarul de predare cel care preda, altfel gestionarul
    -- titular al gestiunii la data de referinta.
    SELECT TOP (1) x.EmployeeId
    FROM (
        SELECT h.FromEmployeeId AS EmployeeId, 0 AS Priority
        FROM inv.InventoryCount AS c JOIN inv.WarehouseHandover AS h ON h.Id = c.HandoverId
        WHERE c.Id = @InventoryCountId AND c.CountType = 3 AND h.FromEmployeeId IS NOT NULL
        UNION ALL
        SELECT k.EmployeeId, 1
        FROM inv.InventoryCount AS c JOIN inv.WarehouseKeeper AS k ON k.WarehouseId = c.WarehouseId AND k.Role = 1
        WHERE c.Id = @InventoryCountId AND k.ValidFrom <= CAST(CAST(c.ReferenceAt AS datetime2(3)) AT TIME ZONE 'UTC' AT TIME ZONE N'E. Europe Standard Time' AS date) AND (k.ValidTo IS NULL OR k.ValidTo >= CAST(CAST(c.ReferenceAt AS datetime2(3)) AT TIME ZONE 'UTC' AT TIME ZONE N'E. Europe Standard Time' AS date))
    ) AS x
    ORDER BY x.Priority;
