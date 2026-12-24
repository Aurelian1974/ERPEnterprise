CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_Start
    @CompanyId        int,
    @Id               bigint,
    @RowVersion       binary(8),
    @StartDeclaration nvarchar(1000) = NULL,
    @UserId           int
AS
BEGIN
    -- Pornirea inventarului (02.05, S6 3.1, regulile 1–5), intr-o tranzactie:
    --   1. verificarile: ciorna (54653), gestiunea (54652), comisia cu presedinte si membru, fara gestionarii gestiunii ca membri (54659), decizia
    --      pentru tipurile 1, 3, 4 si 5 (54663), niciun alt inventar pornit care sa acopere aceleasi articole in gestiune (54651);
    --   2. instantaneul scripticului la momentul pornirii (ReferenceAt): pe cheie (SKU, lot) din soldul curent, iar la articolele urmarite pe serie,
    --      pe fiecare serie in stoc in gestiune; costul unitar = valoarea / cantitatea cheii (sau ultimul cost);
    --   3. listele de numarare, una pe grupa de articole (fara grupa: o lista „Alte articole”); cel putin o lista;
    --   4. blocarea: modul 1 blocheaza gestiunea (S1 4.3) daca nu e deja blocata; modul 2 ingheata articolele din perimetru (usp_StockMovement_Post).
    -- Cifrele (SP-29): inventarul (Status) 1 ciorna, 2 in numarare, 3 numarare inchisa, 4 diferente stabilite; (CountType) 1 anual, 2 periodic, 3 predare,
    -- 4 inopinat, 5 eveniment; (ScopeKind) 1 toata gestiunea, 2 selectie; (FreezeMode) 1 gestiunea, 2 articolele din perimetru; comisia (Role) 1 presedinte,
    -- 2 membru; gestiunea (Kind) 3 tranzit; urmarirea (TrackingMode) 0 fara, 3 serie, 4 serie si lot; seria (Serial.Status) 1 in stoc.
    -- Soldul se cauta cu firma in filtru, pe IX_Stock_ItemVariantId (CompanyId, ItemVariantId) (SQL-16c, R151).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Version binary(8), @WarehouseId int, @DepotId int, @CountType tinyint, @ScopeKind tinyint, @FreezeMode tinyint,
        @DecisionNo nvarchar(40), @Number nvarchar(40);
    SELECT @Status = Status, @Version = RowVersion, @WarehouseId = WarehouseId, @DepotId = DepotId, @CountType = CountType, @ScopeKind = ScopeKind,
        @FreezeMode = FreezeMode, @DecisionNo = DecisionNo, @Number = Number
    FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 54018, N'Inventarul nu există în firma curentă.', 1;
    IF @Version <> @RowVersion
        THROW 54014, N'Inventarul a fost modificat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 54653, N'Doar un inventar în ciornă se poate porni.', 1;
    IF NOT EXISTS (SELECT 1 FROM inv.Warehouse WITH (UPDLOCK, ROWLOCK) WHERE Id = @WarehouseId AND IsActive = 1 AND Kind <> 3)
        THROW 54652, N'Inventarul se face pe o gestiune activă a firmei, nu pe tranzit.', 1;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date);
    IF NOT EXISTS (SELECT 1 FROM inv.InventoryCommissionMember WHERE InventoryCountId = @Id AND Role = 1)
       OR NOT EXISTS (SELECT 1 FROM inv.InventoryCommissionMember WHERE InventoryCountId = @Id AND Role = 2)
        THROW 54659, N'Comisia are un președinte și cel puțin un membru.', 1;
    IF EXISTS (SELECT 1 FROM inv.InventoryCommissionMember AS m
               JOIN inv.WarehouseKeeper AS k ON k.EmployeeId = m.EmployeeId AND k.WarehouseId = @WarehouseId
                   AND k.ValidFrom <= @Today AND (k.ValidTo IS NULL OR k.ValidTo >= @Today)
               WHERE m.InventoryCountId = @Id AND m.Role IN (1, 2))
        THROW 54659, N'Gestionarul gestiunii nu poate fi președinte sau membru al comisiei; el asistă la inventar.', 1;
    IF @CountType IN (1, 3, 4, 5) AND NULLIF(LTRIM(RTRIM(@DecisionNo)), N'') IS NULL
        THROW 54663, N'Inventarul cere numărul deciziei de inventariere.', 1;

    -- Variantele din perimetru (pentru suprapunere si instantaneu); NULL = toata gestiunea.
    DECLARE @Variants TABLE (ItemVariantId int PRIMARY KEY);
    IF @ScopeKind = 2
        INSERT INTO @Variants
        SELECT ItemVariantId FROM inv.InventoryCountScope WHERE InventoryCountId = @Id AND ItemVariantId IS NOT NULL
        UNION
        SELECT v.Id FROM inv.InventoryCountScope AS s JOIN core.Item AS i ON i.ItemGroupId = s.ItemGroupId JOIN core.ItemVariant AS v ON v.ItemId = i.Id
        WHERE s.InventoryCountId = @Id AND s.ItemGroupId IS NOT NULL;

    DECLARE @Overlap nvarchar(40);
    SELECT TOP (1) @Overlap = o.Number
    FROM inv.InventoryCount AS o
    WHERE o.WarehouseId = @WarehouseId AND o.Id <> @Id AND o.Status IN (2, 3, 4)
      AND (@ScopeKind = 1 OR o.ScopeKind = 1
           OR EXISTS (SELECT 1 FROM @Variants AS v
                      WHERE EXISTS (SELECT 1 FROM inv.InventoryCountScope AS s WHERE s.InventoryCountId = o.Id AND s.ItemVariantId = v.ItemVariantId)
                         OR EXISTS (SELECT 1 FROM inv.InventoryCountScope AS s JOIN core.Item AS i ON i.ItemGroupId = s.ItemGroupId
                                    JOIN core.ItemVariant AS iv ON iv.ItemId = i.Id WHERE s.InventoryCountId = o.Id AND iv.Id = v.ItemVariantId)));
    IF @Overlap IS NOT NULL
    BEGIN
        DECLARE @OverlapMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Inventarul ', @Overlap, N' acoperă deja aceleași articole în gestiune.'));
        THROW 54651, @OverlapMessage, 1;
    END;

    -- 2. Instantaneul.
    DECLARE @Now datetime2(0) = SYSUTCDATETIME();
    INSERT INTO inv.InventorySnapshot (InventoryCountId, ItemVariantId, LotId, SerialId, BookQty, UnitCost)
    SELECT @Id, s.ItemVariantId, s.LotId, NULL, s.QtyOnHand,
        CASE WHEN s.QtyOnHand > 0 THEN ROUND(s.CostOnHand / s.QtyOnHand, 6) ELSE ISNULL(s.LastUnitCost, 0) END
    FROM (SELECT x.ItemVariantId, x.LotId, SUM(x.QtyOnHand) AS QtyOnHand, SUM(x.CostOnHand) AS CostOnHand, MAX(x.LastUnitCost) AS LastUnitCost
          FROM inv.Stock AS x
          WHERE x.WarehouseId = @WarehouseId AND (@DepotId IS NULL OR x.DepotKey = @DepotId)
          GROUP BY x.ItemVariantId, x.LotId) AS s
    JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId
    LEFT JOIN inv.ItemStockSettings AS iss ON iss.CompanyId = @CompanyId AND iss.ItemId = v.ItemId
    WHERE s.QtyOnHand <> 0 AND ISNULL(iss.TrackingMode, 0) NOT IN (3, 4)
      AND (@ScopeKind = 1 OR s.ItemVariantId IN (SELECT ItemVariantId FROM @Variants));

    INSERT INTO inv.InventorySnapshot (InventoryCountId, ItemVariantId, LotId, SerialId, BookQty, UnitCost)
    SELECT @Id, r.ItemVariantId, r.LotId, r.Id, 1,
        ISNULL((SELECT CASE WHEN SUM(x.QtyOnHand) > 0 THEN ROUND(SUM(x.CostOnHand) / SUM(x.QtyOnHand), 6) END FROM inv.Stock AS x
                WHERE x.CompanyId = @CompanyId AND x.WarehouseId = @WarehouseId AND x.ItemVariantId = r.ItemVariantId AND x.LotKey = ISNULL(r.LotId, 0)), 0)
    FROM inv.Serial AS r
    JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
    JOIN inv.ItemStockSettings AS iss ON iss.CompanyId = @CompanyId AND iss.ItemId = v.ItemId AND iss.TrackingMode IN (3, 4)
    WHERE r.CompanyId = @CompanyId AND r.WarehouseId = @WarehouseId AND r.Status = 1 AND (@DepotId IS NULL OR ISNULL(r.DepotId, 0) = @DepotId)
      AND (@ScopeKind = 1 OR r.ItemVariantId IN (SELECT ItemVariantId FROM @Variants));

    -- 3. Listele, pe grupa de articole.
    DECLARE @Lists TABLE (ListNo int IDENTITY(1,1), ItemGroupId int, Name nvarchar(200));
    INSERT INTO @Lists (ItemGroupId, Name)
    SELECT g.ItemGroupId, ISNULL(ig.Name, N'Alte articole')
    FROM (SELECT DISTINCT i.ItemGroupId FROM inv.InventorySnapshot AS s JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId JOIN core.Item AS i ON i.Id = v.ItemId
          WHERE s.InventoryCountId = @Id) AS g
    LEFT JOIN core.ItemGroup AS ig ON ig.Id = g.ItemGroupId
    ORDER BY CASE WHEN g.ItemGroupId IS NULL THEN 1 ELSE 0 END, ig.Name;
    IF NOT EXISTS (SELECT 1 FROM @Lists)
        INSERT INTO @Lists (ItemGroupId, Name) VALUES (NULL, N'Lista 1');

    INSERT INTO inv.InventoryList (InventoryCountId, ListNo, Name, ItemGroupId, CreatedBy)
    SELECT @Id, ListNo, Name, ItemGroupId, @UserId FROM @Lists;

    UPDATE s SET InventoryListId = l.Id
    FROM inv.InventorySnapshot AS s
    JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN inv.InventoryList AS l ON l.InventoryCountId = @Id AND ((l.ItemGroupId = i.ItemGroupId) OR (l.ItemGroupId IS NULL AND i.ItemGroupId IS NULL))
    WHERE s.InventoryCountId = @Id;
    UPDATE inv.InventorySnapshot
    SET InventoryListId = (SELECT MIN(Id) FROM inv.InventoryList WHERE InventoryCountId = @Id)
    WHERE InventoryCountId = @Id AND InventoryListId IS NULL;

    -- 4. Blocarea (modul 1); modul 2 se verifica la inregistrarea miscarilor.
    IF @FreezeMode = 1 AND EXISTS (SELECT 1 FROM inv.Warehouse WHERE Id = @WarehouseId AND IsBlocked = 0)
    BEGIN
        DECLARE @BlockReason nvarchar(250) = CONCAT(N'Inventar ', @Number);
        DECLARE @Ignored TABLE (Id int, RowVersion binary(8), DimensionValueId int, IsActive bit);
        INSERT INTO @Ignored EXEC inv.usp_Warehouse_SetBlocked @CompanyId = @CompanyId, @Id = @WarehouseId, @IsBlocked = 1, @Reason = @BlockReason,
            @RowVersion = NULL, @UserId = @UserId;
    END;

    UPDATE inv.InventoryCount
    SET Status = 2, ReferenceAt = @Now, StartedAt = SYSUTCDATETIME(), StartDeclaration = @StartDeclaration, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT c.Id, c.Number, c.RowVersion, c.WarehouseId, c.CountType, c.ReferenceAt, c.FreezeMode,
        (SELECT COUNT(*) FROM inv.InventorySnapshot WHERE InventoryCountId = @Id) AS SnapshotKeys,
        (SELECT COUNT(*) FROM inv.InventoryList WHERE InventoryCountId = @Id) AS Lists
    FROM inv.InventoryCount AS c WHERE c.Id = @Id;
    SELECT ItemVariantId FROM @Variants ORDER BY ItemVariantId;
END;
