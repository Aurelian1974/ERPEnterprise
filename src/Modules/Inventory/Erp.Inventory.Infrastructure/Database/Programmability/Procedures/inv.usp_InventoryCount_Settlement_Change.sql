CREATE OR ALTER PROCEDURE inv.usp_InventoryCount_Settlement_Change
    @CompanyId  int,
    @Id         bigint,
    @Action     tinyint,      -- 1 incheierea stabilirii, 2 redeschiderea, 3 aprobarea peste prag
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Stabilirea diferentelor (02.05, S6 regula 7, 3.5–3.7):
    --   1 incheierea: fiecare minus are cauze care fac exact minusul (54656), perisabilitatea fiecarui articol e in norma (54657), imputabilul
    --     si diferentele de valoare ale compensarilor au persoane cu 100% (54664); inventarul trece in „diferente stabilite”;
    --   2 redeschiderea: inapoi la „numarare inchisa”, fara aprobare;
    --   3 aprobarea directorului economic, doar la diferente stabilite si doar cand minusul net depaseste CountApprovalThreshold.
    -- Cifrele (SP-29): inventarul (Status) 3 numarare inchisa, 4 diferente stabilite; @Action are valorile 1–3 de mai sus.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Version binary(8);
    SELECT @Status = Status, @Version = RowVersion FROM inv.InventoryCount WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 54018, N'Inventarul nu există în firma curentă.', 1;
    IF @Version <> @RowVersion
        THROW 54014, N'Inventarul a fost modificat de alt utilizator; reîncărcați datele.', 1;

    DECLARE @NetMinus decimal(19,2) = ISNULL((SELECT -SUM(DiffValue) FROM inv.InventoryDifference WHERE InventoryCountId = @Id AND IsForeignSerial = 0), 0);
    DECLARE @Threshold decimal(19,2) = (SELECT CountApprovalThreshold FROM inv.StockSettings WHERE CompanyId = @CompanyId);

    IF @Action = 1
    BEGIN
        IF @Status <> 3
            THROW 54653, N'Stabilirea se încheie după închiderea numărării.', 1;
        DECLARE @Unsettled int = (SELECT COUNT(*) FROM inv.InventoryDifference
                                  WHERE InventoryCountId = @Id AND IsForeignSerial = 0 AND DiffQty < 0 AND SettledQty <> -DiffQty);
        IF @Unsettled > 0
        BEGIN
            DECLARE @UnsettledMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(@Unsettled, N' minusuri nu au cauzele stabilite pentru toată cantitatea.'));
            THROW 54656, @UnsettledMessage, 1;
        END;
        IF EXISTS (SELECT 1 FROM inv.ufn_InventoryShrinkage(@Id) WHERE ShrinkageQty > AdmittedQty)
            THROW 54657, N'Perisabilitatea unui articol depășește norma admisă.', 1;
        IF EXISTS (SELECT 1 FROM inv.InventoryDifference AS d WHERE d.InventoryCountId = @Id AND d.ChargeableQty > 0
                   AND ISNULL((SELECT SUM(SharePct) FROM inv.InventoryImputation WHERE InventoryDifferenceId = d.Id), 0) <> 100)
           OR EXISTS (SELECT 1 FROM inv.InventoryCompensation AS x WHERE x.InventoryCountId = @Id AND x.ValueDiff > 0
                      AND ISNULL((SELECT SUM(SharePct) FROM inv.InventoryImputation WHERE InventoryCompensationId = x.Id), 0) <> 100)
            THROW 54664, N'Imputările cer persoanele cu procente care fac 100%%.', 1;

        UPDATE inv.InventoryCount SET Status = 4, SettledAt = SYSUTCDATETIME(), SettledBy = @UserId, ApprovedAt = NULL, ApprovedBy = NULL,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END
    ELSE IF @Action = 2
    BEGIN
        IF @Status <> 4
            THROW 54653, N'Se redeschide doar un inventar cu diferențele stabilite.', 1;
        UPDATE inv.InventoryCount SET Status = 3, SettledAt = NULL, SettledBy = NULL, ApprovedAt = NULL, ApprovedBy = NULL,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END
    ELSE IF @Action = 3
    BEGIN
        IF @Status <> 4
            THROW 54653, N'Se aprobă doar un inventar cu diferențele stabilite.', 1;
        IF @Threshold IS NULL OR @NetMinus <= @Threshold
            THROW 54653, N'Minusul net al inventarului nu depășește pragul de aprobare.', 1;
        UPDATE inv.InventoryCount SET ApprovedAt = SYSUTCDATETIME(), ApprovedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END
    ELSE
        THROW 54653, N'Acțiune necunoscută.', 1;

    SELECT Id, Number, RowVersion, Status,
        CAST(CASE WHEN @Threshold IS NOT NULL AND @NetMinus > @Threshold THEN 1 ELSE 0 END AS bit) AS NeedsApproval,
        CAST(CASE WHEN ApprovedAt IS NOT NULL THEN 1 ELSE 0 END AS bit) AS IsApproved
    FROM inv.InventoryCount WHERE Id = @Id;
END;
