CREATE OR ALTER PROCEDURE fa.usp_DepreciationRun_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Fisa de amortizare lunara (02.15 M3 3.2, ecranul m3-01; pasul M3.4): antetul cu totalurile, liniile agregate pe regim, grupa, centru de cost si
    -- fel (aceeasi forma ca simularea din fa.usp_DepreciationRun_Generate), exceptiile si recuperarile pe fisa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.PeriodMonth, r.Number, r.Status, r.BookAmount, r.TaxAmount, r.IfrsAmount, r.SurplusAmount, r.AssetCount, r.TransactionTypeId,
           r.AccountingDate, r.GeneratedBy, r.GeneratedAt, r.ValidatedAt, r.ReversalDate, r.ReversalReason, r.RowVersion
    FROM fa.DepreciationRun AS r
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    SELECT l.BookCode, l.AssetGroupId, g.Code AS AssetGroupCode, g.Name AS AssetGroupName, g.DepreciationAccountCode, l.CostCenterId, cc.Code AS CostCenterCode,
           l.LineKind, SUM(l.Amount) AS Amount, COUNT(*) AS Lines
    FROM fa.DepreciationRunLine AS l
    JOIN fa.DepreciationRun AS r ON r.Id = l.DepreciationRunId
    JOIN fa.AssetGroup AS g ON g.Id = l.AssetGroupId
    LEFT JOIN core.DimensionValue AS cc ON cc.Id = l.CostCenterId
    WHERE l.DepreciationRunId = @Id AND r.CompanyId = @CompanyId
    GROUP BY l.BookCode, l.AssetGroupId, g.Code, g.Name, g.DepreciationAccountCode, l.CostCenterId, cc.Code, l.LineKind
    ORDER BY l.BookCode, g.Code, cc.Code, l.LineKind;

    SELECT e.AssetId, a.InventoryNumber, a.Name, e.BookCode, e.Kind, e.IsBlocking, e.Detail
    FROM fa.DepreciationRunException AS e
    JOIN fa.DepreciationRun AS r ON r.Id = e.DepreciationRunId
    JOIN fa.Asset AS a ON a.Id = e.AssetId
    WHERE e.DepreciationRunId = @Id AND r.CompanyId = @CompanyId
    ORDER BY e.IsBlocking DESC, e.Kind, a.InventoryNumber;

    SELECT l.AssetId, a.InventoryNumber, a.Name, l.BookCode, l.PlanMonth, l.Amount, l.Reason
    FROM fa.DepreciationRunLine AS l
    JOIN fa.DepreciationRun AS r ON r.Id = l.DepreciationRunId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE l.DepreciationRunId = @Id AND r.CompanyId = @CompanyId AND l.LineKind = 'CATCH_UP'
    ORDER BY a.InventoryNumber, l.BookCode, l.PlanMonth;
END;
