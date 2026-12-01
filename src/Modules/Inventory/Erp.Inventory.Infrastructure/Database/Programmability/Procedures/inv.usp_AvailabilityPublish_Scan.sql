CREATE OR ALTER PROCEDURE inv.usp_AvailabilityPublish_Scan
    @CompanyId int
AS
BEGIN
    -- Disponibilul publicat (02.05, S5 5.1; jobul de 5 minute, DisponibilModificat): pe gestiunile firmei marcate PublishesAvailability, disponibilul
    -- curent pe SKU (suma depozitelor, nu sub zero) se compara cu ultimul publicat; se intorc doar schimbarile (inclusiv SKU-urile care au disparut,
    -- cu 0, si toate SKU-urile unei gestiuni care nu mai e publica, cu 0, ca sa fie scoase) si se pastreaza noul instantaneu.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    CREATE TABLE #Current (WarehouseId int NOT NULL, ItemVariantId int NOT NULL, Available decimal(19,6) NOT NULL, PRIMARY KEY (WarehouseId, ItemVariantId));
    INSERT INTO #Current
    SELECT k.WarehouseId, k.ItemVariantId, CASE WHEN SUM(a.Available) > 0 THEN SUM(a.Available) ELSE 0 END
    FROM (SELECT DISTINCT s.WarehouseId, s.DepotKey, s.ItemVariantId FROM inv.Stock AS s
          JOIN inv.Warehouse AS w ON w.Id = s.WarehouseId AND w.CompanyId = @CompanyId AND w.PublishesAvailability = 1) AS k
    CROSS APPLY inv.ufn_StockKeyAvailability(k.WarehouseId, k.DepotKey, k.ItemVariantId, NULL) AS a
    GROUP BY k.WarehouseId, k.ItemVariantId;

    CREATE TABLE #Changed (WarehouseId int NOT NULL, ItemVariantId int NOT NULL, Available decimal(19,6) NOT NULL);
    INSERT INTO #Changed
    SELECT c.WarehouseId, c.ItemVariantId, c.Available
    FROM #Current AS c
    LEFT JOIN inv.PublishedAvailability AS p ON p.WarehouseId = c.WarehouseId AND p.ItemVariantId = c.ItemVariantId
    WHERE (p.Id IS NULL AND c.Available <> 0) OR p.Available <> c.Available;
    INSERT INTO #Changed
    SELECT p.WarehouseId, p.ItemVariantId, 0
    FROM inv.PublishedAvailability AS p
    JOIN inv.Warehouse AS w ON w.Id = p.WarehouseId AND w.CompanyId = @CompanyId
    WHERE p.Available <> 0 AND NOT EXISTS (SELECT 1 FROM #Current AS c WHERE c.WarehouseId = p.WarehouseId AND c.ItemVariantId = p.ItemVariantId);

    DECLARE @Now datetime2(3) = SYSUTCDATETIME();
    MERGE inv.PublishedAvailability WITH (HOLDLOCK) AS target
    USING #Changed AS source ON target.WarehouseId = source.WarehouseId AND target.ItemVariantId = source.ItemVariantId
    WHEN MATCHED THEN UPDATE SET Available = source.Available, PublishedAt = @Now
    WHEN NOT MATCHED THEN INSERT (WarehouseId, ItemVariantId, Available, PublishedAt) VALUES (source.WarehouseId, source.ItemVariantId, source.Available, @Now);

    SELECT ItemVariantId, WarehouseId, Available FROM #Changed ORDER BY ItemVariantId, WarehouseId;
END;
