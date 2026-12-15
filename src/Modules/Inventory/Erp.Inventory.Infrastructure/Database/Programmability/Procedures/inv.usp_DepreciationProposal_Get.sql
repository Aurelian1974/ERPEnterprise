CREATE OR ALTER PROCEDURE inv.usp_DepreciationProposal_Get
    @CompanyId   int,
    @Id          int = NULL,
    @WarehouseId int = NULL,
    @Status      tinyint = NULL
AS
BEGIN
    -- Propunerile de depreciere din vechimea stocului (02.05, S7 3.4): lista (fara @Id, cele mai noi intai, cel mult 500) sau una cu liniile.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) p.Id, p.Number, p.WarehouseId, w.Code AS WarehouseCode, w.Name AS WarehouseName, w.DimensionValueId AS WarehouseDimensionId, p.AtDate,
        p.Status, p.TotalValue, p.TotalDepreciation, cu.UserName AS CreatedByName, p.CreatedAt, du.UserName AS DecidedByName, p.DecidedAt, p.RowVersion
    FROM inv.DepreciationProposal AS p
    JOIN inv.Warehouse AS w ON w.Id = p.WarehouseId
    LEFT JOIN core.[User] AS cu ON cu.Id = p.CreatedBy
    LEFT JOIN core.[User] AS du ON du.Id = p.DecidedBy
    WHERE p.CompanyId = @CompanyId AND (@Id IS NULL OR p.Id = @Id) AND (@WarehouseId IS NULL OR p.WarehouseId = @WarehouseId)
      AND (@Status IS NULL OR p.Status = @Status)
    ORDER BY p.Id DESC;

    SELECT l.Id, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.LotId, lot.LotCode, l.FromDays, l.Qty, l.Value, l.DepreciationPct AS [Percent], l.Amount, l.Reason
    FROM inv.DepreciationProposalLine AS l
    JOIN inv.DepreciationProposal AS p ON p.Id = l.DepreciationProposalId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN inv.Lot AS lot ON lot.Id = l.LotId
    WHERE @Id IS NOT NULL AND p.Id = @Id AND p.CompanyId = @CompanyId
    ORDER BY v.Code, lot.LotCode, l.FromDays;
END;
