CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_FinalizeBegin
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Inceputul finalizarii (02.05, S6 3.9 pasul 1), in tranzactia finalizarii: blocheaza inventarul si verifica diferentele stabilite (54656),
    -- perisabilitatea in norma (54657), imputarile complete (54664), aprobarea peste prag (54665) si procesul-verbal semnat atasat (54663).
    -- Intoarce antetul, diferentele de inregistrat (fara seriile din alta gestiune), corectiile de lot (documentul SL) si motivele COUNT_*.
    -- Cifrele (SP-29): inventarul (Status) 4 diferente stabilite; compensarea (Kind) 2 corectie de lot.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Version binary(8), @ApprovedAt datetime2(3), @MinutesFileId int;
    SELECT @Status = Status, @Version = RowVersion, @ApprovedAt = ApprovedAt, @MinutesFileId = MinutesFileId
    FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 54018, N'Inventarul nu există în firma curentă.', 1;
    IF @Version <> @RowVersion
        THROW 54014, N'Inventarul a fost modificat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 4
        THROW 54653, N'Se finalizează doar un inventar cu diferențele stabilite.', 1;
    IF EXISTS (SELECT 1 FROM inv.InventoryDifference WHERE InventoryCountId = @Id AND IsForeignSerial = 0 AND DiffQty < 0 AND SettledQty <> -DiffQty)
        THROW 54656, N'Există minusuri fără cauze stabilite pentru toată cantitatea.', 1;
    IF EXISTS (SELECT 1 FROM inv.ufn_InventoryShrinkage(@Id) WHERE ShrinkageQty > AdmittedQty)
        THROW 54657, N'Perisabilitatea unui articol depășește norma admisă.', 1;
    IF EXISTS (SELECT 1 FROM inv.InventoryDifference AS d WHERE d.InventoryCountId = @Id AND d.ChargeableQty > 0
               AND ISNULL((SELECT SUM(SharePct) FROM inv.InventoryImputation WHERE InventoryDifferenceId = d.Id), 0) <> 100)
       OR EXISTS (SELECT 1 FROM inv.InventoryCompensation AS x WHERE x.InventoryCountId = @Id AND x.ValueDiff > 0
                  AND ISNULL((SELECT SUM(SharePct) FROM inv.InventoryImputation WHERE InventoryCompensationId = x.Id), 0) <> 100)
        THROW 54664, N'Imputările cer persoanele cu procente care fac 100%%.', 1;

    DECLARE @Threshold decimal(19,2) = (SELECT CountApprovalThreshold FROM inv.StockSettings WHERE CompanyId = @CompanyId);
    DECLARE @NetMinus decimal(19,2) = ISNULL((SELECT -SUM(DiffValue) FROM inv.InventoryDifference WHERE InventoryCountId = @Id AND IsForeignSerial = 0), 0);
    IF @Threshold IS NOT NULL AND @NetMinus > @Threshold AND @ApprovedAt IS NULL
        THROW 54665, N'Minusul net depășește pragul: inventarul cere aprobarea directorului economic.', 1;
    IF @MinutesFileId IS NULL
        THROW 54663, N'Atașați procesul-verbal de inventariere semnat înainte de finalizare.', 1;

    SELECT c.Id, c.Number, c.WarehouseId, w.Kind AS WarehouseKind, c.DepotId, CAST(CAST(c.ReferenceAt AS datetime2(3)) AT TIME ZONE 'UTC' AT TIME ZONE N'GTB Standard Time' AS date) AS ReferenceDate, c.CountType, c.HandoverId
    FROM inv.InventoryCount AS c JOIN inv.Warehouse AS w ON w.Id = c.WarehouseId
    WHERE c.Id = @Id;

    SELECT d.Id, d.ItemVariantId, d.LotId, d.NewLotCode, d.NewExpiryDate, d.SerialId, d.DiffQty, d.UnitCost, d.CompensatedQty, d.LotCorrectionQty,
        d.ShrinkageQty, d.ChargeableQty, d.NonChargeableQty
    FROM inv.InventoryDifference AS d
    WHERE d.InventoryCountId = @Id AND d.IsForeignSerial = 0 AND d.DiffQty <> 0
    ORDER BY d.Id;

    SELECT x.Id, m.ItemVariantId, m.LotId AS FromLotId, p.LotId AS ToLotId, p.NewLotCode, p.NewExpiryDate, x.Qty
    FROM inv.InventoryCompensation AS x
    JOIN inv.InventoryDifference AS m ON m.Id = x.MinusDifferenceId
    JOIN inv.InventoryDifference AS p ON p.Id = x.PlusDifferenceId
    WHERE x.InventoryCountId = @Id AND x.Kind = 2
    ORDER BY x.Id;

    SELECT Code, Id FROM inv.MovementReason WHERE CompanyId IS NULL AND Code LIKE 'COUNT[_]%';
END;
