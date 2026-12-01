CREATE OR ALTER PROCEDURE inv.usp_DepreciationProposal_Create
    @CompanyId   int,
    @WarehouseId int,
    @AtDate      date,
    @Lines       inv.tt_DepreciationProposalLine READONLY,
    @UserId      int
AS
BEGIN
    -- Propunerea de depreciere din vechimea stocului (02.05, S7 3.4), pe o gestiune: anuleaza ciorna anterioara a gestiunii si scrie una noua cu
    -- liniile date (intervalele cu procent). Aprobarea (inv.usp_DepreciationProposal_Decide) o trimite la C2.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM inv.Warehouse WHERE Id = @WarehouseId AND CompanyId = @CompanyId)
        THROW 54018, N'Gestiunea nu există în firma curentă.', 1;
    IF NOT EXISTS (SELECT 1 FROM @Lines)
        THROW 54018, N'Gestiunea nu are stoc în intervalele cu procent de depreciere.', 1;

    UPDATE inv.DepreciationProposal
    SET Status = 3, DecidedAt = SYSUTCDATETIME(), DecidedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND WarehouseId = @WarehouseId AND Status = 1;

    DECLARE @Id int;
    INSERT INTO inv.DepreciationProposal (CompanyId, WarehouseId, AtDate, TotalValue, TotalDepreciation, CreatedBy)
    SELECT @CompanyId, @WarehouseId, @AtDate, SUM(Value), SUM(Amount), @UserId FROM @Lines;
    SET @Id = SCOPE_IDENTITY();

    INSERT INTO inv.DepreciationProposalLine (DepreciationProposalId, ItemVariantId, LotId, FromDays, Qty, Value, DepreciationPct, Amount, Reason)
    SELECT @Id, ItemVariantId, LotId, FromDays, Qty, Value, DepreciationPct, Amount, Reason FROM @Lines ORDER BY RowNo;

    SELECT @Id AS Id;
END;
