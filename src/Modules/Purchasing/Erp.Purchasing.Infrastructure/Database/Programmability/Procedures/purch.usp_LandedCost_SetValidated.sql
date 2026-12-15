CREATE OR ALTER PROCEDURE purch.usp_LandedCost_SetValidated
    @Id                bigint,
    @StockAdjustmentId int = NULL,
    @UserId            int
AS
BEGIN
    -- SP-25, exceptie: apelata pe repartizarea abia salvata cu @CompanyId, in aceeasi tranzactie.
    -- CA-NIR trimis Stocurilor (02.04 A6 4.5 pasii 4–5): documentul CA al Stocurilor (validat imediat sub prag sau lasat contabilului de stocuri).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE purch.LandedCostAllocation
    SET [Status] = 3, StockAdjustmentId = @StockAdjustmentId, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId
    WHERE Id = @Id;
END;
