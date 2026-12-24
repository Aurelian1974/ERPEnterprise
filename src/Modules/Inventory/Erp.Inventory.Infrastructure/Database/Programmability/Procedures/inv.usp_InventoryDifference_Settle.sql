CREATE OR ALTER PROCEDURE inv.usp_InventoryDifference_Settle
    @CompanyId           int,
    @InventoryCountId    bigint,
    @Id                  bigint,
    @ShrinkageQty        decimal(19,6),
    @ChargeableQty       decimal(19,6),
    @NonChargeableQty    decimal(19,6),
    @NonChargeableReason nvarchar(400) = NULL,
    @ReplacementPrice    decimal(19,6) = NULL,
    @Imputations         inv.tt_Imputation READONLY,
    @RowVersion          binary(8),
    @UserId              int
AS
BEGIN
    -- Stabilirea manuala a unei diferente (02.05, S6 3.5, 3.7): perisabilitatea, imputabilul (cu persoanele si pretul de inlocuire) si
    -- neimputabilul (cu motivul); compensarile si corectiile de lot se stabilesc prin perechi. Reguli: doar minusurile au cauze (pe plus 54657
    -- la perisabilitate, 54656 la celelalte); suma partilor nu depaseste minusul (54656); perisabilitatea articolului nu depaseste norma admisa
    -- (54657); imputabilul cere persoane cu procente care fac 100 (54664). Inventarul nu e cu numararea inchisa: 54653.
    -- Cifrele (SP-29): inventarul (Status) 3 numarare inchisa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @CountId bigint, @Status tinyint, @Version binary(8), @DiffQty decimal(19,6), @Paired decimal(19,6), @Foreign bit, @VariantId int;
    SELECT @CountId = c.Id, @Status = c.Status, @Version = d.RowVersion, @DiffQty = d.DiffQty, @Paired = d.CompensatedQty + d.LotCorrectionQty,
        @Foreign = d.IsForeignSerial, @VariantId = d.ItemVariantId
    FROM inv.InventoryDifference AS d WITH (UPDLOCK, ROWLOCK)
    JOIN inv.InventoryCount AS c WITH (UPDLOCK, ROWLOCK) ON c.Id = d.InventoryCountId
    WHERE d.Id = @Id AND d.InventoryCountId = @InventoryCountId AND c.CompanyId = @CompanyId;
    IF @CountId IS NULL
        THROW 54018, N'Diferența de inventar nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 54653, N'Cauzele se stabilesc după închiderea numărării și înainte de încheierea stabilirii.', 1;
    IF @Version <> @RowVersion
        THROW 54014, N'Diferența a fost modificată de alt utilizator; reîncărcați datele.', 1;
    IF @ShrinkageQty < 0 OR @ChargeableQty < 0 OR @NonChargeableQty < 0
        THROW 54656, N'Cantitățile stabilite sunt pozitive sau zero.', 1;
    IF (@DiffQty >= 0 OR @Foreign = 1) AND @ShrinkageQty > 0
        THROW 54657, N'Perisabilitatea se aplică doar pe minusuri.', 1;
    IF (@DiffQty >= 0 OR @Foreign = 1) AND (@ChargeableQty > 0 OR @NonChargeableQty > 0)
        THROW 54656, N'Doar minusurile au cauze de stabilit.', 1;
    IF @DiffQty < 0 AND @Paired + @ShrinkageQty + @ChargeableQty + @NonChargeableQty > -@DiffQty
        THROW 54656, N'Suma cauzelor depășește minusul liniei.', 1;

    DECLARE @Admitted decimal(19,6), @OtherShrinkage decimal(19,6), @NormId int;
    SELECT @Admitted = f.AdmittedQty, @NormId = f.ShrinkageNormId FROM inv.ufn_InventoryShrinkage(@CountId) AS f WHERE f.ItemVariantId = @VariantId;
    SELECT @OtherShrinkage = ISNULL(SUM(ShrinkageQty), 0) FROM inv.InventoryDifference
    WHERE InventoryCountId = @CountId AND ItemVariantId = @VariantId AND Id <> @Id;
    IF @ShrinkageQty > 0 AND @OtherShrinkage + @ShrinkageQty > ISNULL(@Admitted, 0)
    BEGIN
        DECLARE @ShrinkMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Perisabilitatea depășește norma admisă pentru articol (', FORMAT(ISNULL(@Admitted, 0), N'0.######'),
            N'; deja aplicat pe alte linii ', FORMAT(@OtherShrinkage, N'0.######'), N').'));
        THROW 54657, @ShrinkMessage, 1;
    END;

    IF @ChargeableQty > 0 AND (NOT EXISTS (SELECT 1 FROM @Imputations) OR (SELECT SUM(SharePct) FROM @Imputations) <> 100
        OR EXISTS (SELECT 1 FROM @Imputations WHERE (EmployeeId IS NULL AND PartnerId IS NULL) OR (EmployeeId IS NOT NULL AND PartnerId IS NOT NULL)
                   OR SharePct <= 0))
        THROW 54664, N'Imputabilul cere persoanele (angajat sau partener) cu procente care fac 100%%.', 1;
    IF EXISTS (SELECT 1 FROM @Imputations AS i LEFT JOIN core.Employee AS e ON e.Id = i.EmployeeId AND e.CompanyId = @CompanyId
               WHERE i.EmployeeId IS NOT NULL AND e.Id IS NULL)
       OR EXISTS (SELECT 1 FROM @Imputations AS i LEFT JOIN core.Partner AS p ON p.Id = i.PartnerId WHERE i.PartnerId IS NOT NULL AND p.Id IS NULL)
        THROW 54018, N'Persoana imputată nu există.', 1;

    UPDATE inv.InventoryDifference
    SET ShrinkageQty = @ShrinkageQty, ShrinkageNormId = CASE WHEN @ShrinkageQty > 0 THEN @NormId END, ChargeableQty = @ChargeableQty,
        NonChargeableQty = @NonChargeableQty, NonChargeableReason = CASE WHEN @NonChargeableQty > 0 THEN @NonChargeableReason END,
        ReplacementPrice = ISNULL(@ReplacementPrice, ISNULL(ReplacementPrice, UnitCost)), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    DELETE FROM inv.InventoryImputation WHERE InventoryDifferenceId = @Id;
    IF @ChargeableQty > 0
        INSERT INTO inv.InventoryImputation (InventoryCountId, InventoryDifferenceId, EmployeeId, PartnerId, SharePct, CreatedBy)
        SELECT @CountId, @Id, EmployeeId, PartnerId, SharePct, @UserId FROM @Imputations;

    SELECT Id, RowVersion FROM inv.InventoryDifference WHERE Id = @Id;
END;
