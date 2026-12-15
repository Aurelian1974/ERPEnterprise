CREATE OR ALTER PROCEDURE fa.usp_AssetReport_Impairments
    @CompanyId  int
AS
BEGIN
    -- Raportul „Deprecieri active” (02.15 M4 10; pasul M4.9): fisele active cu ajustarea pentru depreciere deschisa (29xx) pe BOOK, cu valoarea neta si
    -- ultima evaluare (deprecierea sau reluarea validata cea mai recenta).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id, a.InventoryNumber, a.Name, g.Code AS AssetGroupCode, v.GrossValue, v.AccumulatedDepreciation, v.Impairment,
           v.GrossValue - v.AccumulatedDepreciation - v.Impairment AS NetValue, e.Number AS LastNumber, e.TransactionCode AS LastTransactionCode,
           e.DocumentDate AS LastDate, e.RecoverableValue AS LastRecoverableValue
    FROM fa.Asset AS a
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = a.Id AND v.BookCode = 'BOOK'
    OUTER APPLY (SELECT TOP (1) d.Number, tt.Code AS TransactionCode, d.DocumentDate, l.RecoverableValue
                 FROM fa.AssetValueChangeLine AS l
                 JOIN fa.AssetValueChange AS d ON d.Id = l.AssetValueChangeId
                 JOIN core.TransactionType AS tt ON tt.Id = d.TransactionTypeId
                 WHERE l.AssetId = a.Id AND d.Status = 3 AND d.ChangeKind IN ('IMPAIRMENT', 'IMPAIRMENT_REVERSAL')
                 ORDER BY d.DocumentDate DESC, d.Id DESC) AS e
    WHERE a.CompanyId = @CompanyId AND a.Status IN (2, 3, 4) AND v.Impairment <> 0
    ORDER BY a.InventoryNumberKey;
END;
