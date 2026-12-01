CREATE OR ALTER PROCEDURE inv.usp_InventoryDifference_SetDepreciation
    @CompanyId        int,
    @InventoryCountId bigint,
    @Id               bigint,
    @IsProposal       bit,
    @Pct              decimal(5,2) = NULL,
    @Reason           nvarchar(400) = NULL,
    @UserId           int
AS
BEGIN
    -- Propunerea de depreciere a unei linii (02.05, S6 3.8): bunuri depreciate sau cu miscare lenta, cu procentul si motivul, trimise la C2 la
    -- finalizare, fara miscare de stoc. Doar dupa inchiderea numararii si inainte de finalizare: 54653.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT c.Status FROM inv.InventoryDifference AS d JOIN inv.InventoryCount AS c ON c.Id = d.InventoryCountId
                               WHERE d.Id = @Id AND d.InventoryCountId = @InventoryCountId AND c.CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 54018, N'Diferența de inventar nu există în firma curentă.', 1;
    IF @Status NOT IN (3, 4)
        THROW 54653, N'Propunerile de depreciere se fac după închiderea numărării și înainte de finalizare.', 1;
    IF @IsProposal = 1 AND (@Pct IS NULL OR @Pct <= 0 OR @Pct > 100 OR NULLIF(LTRIM(@Reason), N'') IS NULL)
        THROW 54018, N'Propunerea de depreciere cere procentul (între 0 și 100) și motivul.', 1;

    UPDATE inv.InventoryDifference
    SET IsDepreciationProposal = @IsProposal, DepreciationPct = CASE WHEN @IsProposal = 1 THEN @Pct END,
        DepreciationReason = CASE WHEN @IsProposal = 1 THEN @Reason END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT Id, RowVersion FROM inv.InventoryDifference WHERE Id = @Id;
END;
