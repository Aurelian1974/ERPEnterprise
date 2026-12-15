CREATE OR ALTER PROCEDURE fa.usp_AssetTransfer_List
    @CompanyId   int,
    @Status      tinyint = NULL,
    @DateFrom    date = NULL,
    @DateTo      date = NULL,
    @Unconfirmed bit = 0
AS
BEGIN
    -- Bonurile de miscare ale firmei (02.15 M4 3.1), cele mai noi intai: numarul de fise, primitorul, fisele inca neprimite. @Unconfirmed = 1: numai
    -- bonurile validate care asteapta primirea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT t.Id, t.Number, t.DocumentDate, tt.Code AS TransactionCode, t.Status, r.Name AS ReasonName,
           CASE WHEN te.Id IS NOT NULL THEN CONCAT(te.FirstName, N' ', te.LastName) END AS ToEmployeeName, t.RequiresReceipt,
           x.AssetCount, CASE WHEN t.RequiresReceipt = 1 AND t.Status = 3 THEN x.PendingCount ELSE 0 END AS PendingReceiptCount
    FROM fa.AssetTransfer AS t
    JOIN core.TransactionType AS tt ON tt.Id = t.TransactionTypeId
    LEFT JOIN fa.AssetReason AS r ON r.Id = t.ReasonId
    LEFT JOIN core.Employee AS te ON te.Id = t.ToEmployeeId
    CROSS APPLY (SELECT COUNT(*) AS AssetCount, SUM(CASE WHEN l.ReceivedAt IS NULL THEN 1 ELSE 0 END) AS PendingCount
                 FROM fa.AssetTransferLine AS l WHERE l.AssetTransferId = t.Id) AS x
    WHERE t.CompanyId = @CompanyId
      AND (@Status IS NULL OR t.Status = @Status)
      AND (@DateFrom IS NULL OR t.DocumentDate >= @DateFrom)
      AND (@DateTo IS NULL OR t.DocumentDate <= @DateTo)
      AND (@Unconfirmed = 0 OR (t.Status = 3 AND t.RequiresReceipt = 1 AND x.PendingCount > 0))
    ORDER BY t.DocumentDate DESC, t.Id DESC;
END;
