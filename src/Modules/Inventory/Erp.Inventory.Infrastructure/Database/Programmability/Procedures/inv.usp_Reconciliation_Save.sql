CREATE OR ALTER PROCEDURE inv.usp_Reconciliation_Save
    @CompanyId int,
    @AtDate    date,
    @RunKind   tinyint,
    @Lines     inv.tt_ReconciliationLine READONLY,
    @UserId    int
AS
BEGIN
    -- O rulare a concordantei (02.05, S7 3.3): inlocuieste rularea de acelasi fel de la aceeasi data, cu liniile pe gestiune. O explicatie data
    -- la aceeasi data pentru aceeasi gestiune ramane valabila daca diferenta e aceeasi.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Kept TABLE (WarehouseId int PRIMARY KEY, Difference decimal(19,2), Reason nvarchar(400), Document nvarchar(100), ExplainedAt datetime2(3),
        ExplainedBy int);
    INSERT INTO @Kept (WarehouseId, Difference, Reason, Document, ExplainedAt, ExplainedBy)
    SELECT x.WarehouseId, x.Difference, x.ExplanationReason, x.ExplanationDocument, x.ExplainedAt, x.ExplainedBy
    FROM (
        SELECT l.WarehouseId, l.Difference, l.ExplanationReason, l.ExplanationDocument, l.ExplainedAt, l.ExplainedBy,
            ROW_NUMBER() OVER (PARTITION BY l.WarehouseId ORDER BY l.ExplainedAt DESC) AS N
        FROM inv.ReconciliationLine AS l JOIN inv.ReconciliationRun AS r ON r.Id = l.ReconciliationRunId
        WHERE r.CompanyId = @CompanyId AND r.AtDate = @AtDate AND l.IsExplained = 1
    ) AS x
    WHERE x.N = 1;

    DELETE FROM inv.ReconciliationRun WHERE CompanyId = @CompanyId AND AtDate = @AtDate AND RunKind = @RunKind;

    INSERT INTO inv.ReconciliationRun (CompanyId, AtDate, RunKind, IsBalanced, StockTotal, LedgerTotal, CreatedBy)
    SELECT @CompanyId, @AtDate, @RunKind, CASE WHEN EXISTS (SELECT 1 FROM @Lines WHERE LedgerValue <> StockValue) THEN 0 ELSE 1 END,
        ISNULL(SUM(StockValue), 0), ISNULL(SUM(LedgerValue), 0), @UserId
    FROM @Lines;
    DECLARE @RunId int = SCOPE_IDENTITY();

    INSERT INTO inv.ReconciliationLine (ReconciliationRunId, WarehouseId, Accounts, StockValue, LedgerValue, Causes, IsExplained, ExplanationReason,
        ExplanationDocument, ExplainedAt, ExplainedBy)
    SELECT @RunId, l.WarehouseId, l.Accounts, l.StockValue, l.LedgerValue, l.Causes,
        CASE WHEN k.WarehouseId IS NOT NULL AND k.Difference = l.LedgerValue - l.StockValue AND l.LedgerValue <> l.StockValue THEN 1 ELSE 0 END,
        CASE WHEN k.Difference = l.LedgerValue - l.StockValue AND l.LedgerValue <> l.StockValue THEN k.Reason END,
        CASE WHEN k.Difference = l.LedgerValue - l.StockValue AND l.LedgerValue <> l.StockValue THEN k.Document END,
        CASE WHEN k.Difference = l.LedgerValue - l.StockValue AND l.LedgerValue <> l.StockValue THEN k.ExplainedAt END,
        CASE WHEN k.Difference = l.LedgerValue - l.StockValue AND l.LedgerValue <> l.StockValue THEN k.ExplainedBy END
    FROM @Lines AS l
    JOIN inv.Warehouse AS w ON w.Id = l.WarehouseId AND w.CompanyId = @CompanyId
    LEFT JOIN @Kept AS k ON k.WarehouseId = l.WarehouseId;

    SELECT @RunId AS Id;
END;
