CREATE OR ALTER PROCEDURE inv.usp_Reconciliation_Get
    @CompanyId int,
    @AtDate    date = NULL,
    @RunId     int = NULL
AS
BEGIN
    -- Ultima rulare a concordantei (02.05, S7 3.3; macheta s7-01): la data ceruta sau cea mai recenta, cu liniile pe gestiune, diferentele
    -- neexplicate intai.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @RunId = (SELECT TOP (1) Id FROM inv.ReconciliationRun
                          WHERE CompanyId = @CompanyId AND (@RunId IS NULL OR Id = @RunId) AND (@AtDate IS NULL OR AtDate = @AtDate)
                          ORDER BY AtDate DESC, CreatedAt DESC, Id DESC);

    SELECT r.Id, r.AtDate, r.RunKind, r.IsBalanced, r.StockTotal, r.LedgerTotal, r.CreatedAt FROM inv.ReconciliationRun AS r WHERE r.Id = @RunId;

    SELECT l.Id, l.WarehouseId, w.Code AS WarehouseCode, w.Name AS WarehouseName, w.DimensionValueId AS WarehouseDimensionId, l.Accounts, l.StockValue,
        l.LedgerValue, l.Difference, l.Causes, l.IsExplained, l.ExplanationReason, l.ExplanationDocument, u.UserName AS ExplainedByName, l.ExplainedAt,
        l.RowVersion
    FROM inv.ReconciliationLine AS l
    JOIN inv.Warehouse AS w ON w.Id = l.WarehouseId
    LEFT JOIN core.[User] AS u ON u.Id = l.ExplainedBy
    WHERE l.ReconciliationRunId = @RunId
    ORDER BY CASE WHEN l.Difference <> 0 AND l.IsExplained = 0 THEN 0 WHEN l.Difference <> 0 THEN 1 ELSE 2 END, w.Code;
END;
