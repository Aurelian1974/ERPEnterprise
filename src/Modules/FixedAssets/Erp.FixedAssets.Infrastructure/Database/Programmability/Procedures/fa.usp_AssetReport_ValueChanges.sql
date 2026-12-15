CREATE OR ALTER PROCEDURE fa.usp_AssetReport_ValueChanges
    @CompanyId     int,
    @Year          smallint,
    @AssetGroupId  int = NULL
AS
BEGIN
    -- Raportul „Modernizari si reevaluari” (02.15 M4 10; pasul M4.9): documentele validate ale anului (modernizare, reevaluare pe fisa sau in masa),
    -- pe fisa, cu efectul BOOK din jurnal (brutul, amortizarea, rezerva) si rezerva din reevaluare ramasa acum pe bun.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id AS DocumentId, d.Number, tt.Code AS TransactionCode, d.ChangeKind, d.DocumentDate, a.Id AS AssetId, a.InventoryNumber, a.Name,
           g.Code AS AssetGroupCode, SUM(x.GrossDelta) AS GrossDelta, SUM(x.DepreciationDelta) AS DepreciationDelta, SUM(x.ReserveDelta) AS ReserveDelta,
           ISNULL(MAX(v.RevaluationReserve), 0) AS ReserveRemaining
    FROM fa.AssetValueChange AS d
    JOIN core.TransactionType AS tt ON tt.Id = d.TransactionTypeId
    JOIN fa.AssetLedger AS x ON x.DocumentType = 'FixedAssets.AssetValueChange' AND x.DocumentId = d.Id AND x.BookCode = 'BOOK'
    JOIN fa.Asset AS a ON a.Id = x.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = a.Id AND v.BookCode = 'BOOK'
    WHERE d.CompanyId = @CompanyId AND d.Status = 3 AND d.ChangeKind IN ('IMPROVEMENT', 'REVALUATION')
      AND d.DocumentDate >= DATEFROMPARTS(@Year, 1, 1) AND d.DocumentDate < DATEFROMPARTS(@Year + 1, 1, 1)
      AND (@AssetGroupId IS NULL OR a.AssetGroupId = @AssetGroupId)
    GROUP BY d.Id, d.Number, tt.Code, d.ChangeKind, d.DocumentDate, a.Id, a.InventoryNumber, a.Name, g.Code
    ORDER BY d.DocumentDate, d.Id, a.InventoryNumber;
END;
