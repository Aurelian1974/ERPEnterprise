CREATE OR ALTER PROCEDURE fa.usp_AssetReport_Movements
    @CompanyId  int,
    @From       date,
    @To         date
AS
BEGIN
    -- Raportul „Miscari in perioada” (02.15 M4 10; pasul M4.9): liniile bonurilor de miscare validate cu data in perioada, de unde si unde (locul,
    -- responsabilul), si daca primirea asteapta confirmarea; cele mai noi intai.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT t.Id AS TransferId, t.Number, tt.Code AS TransactionCode, t.DocumentDate, a.Id AS AssetId, a.InventoryNumber, a.Name,
           fl.Name AS FromLocationName, CASE WHEN fe.Id IS NOT NULL THEN CONCAT(fe.FirstName, N' ', fe.LastName) END AS FromResponsibleName,
           tl.Name AS ToLocationName, CASE WHEN te.Id IS NOT NULL THEN CONCAT(te.FirstName, N' ', te.LastName) END AS ToResponsibleName,
           CAST(CASE WHEN t.RequiresReceipt = 1 AND l.ReceivedAt IS NULL THEN 1 ELSE 0 END AS bit) AS AwaitingReceipt
    FROM fa.AssetTransfer AS t
    JOIN core.TransactionType AS tt ON tt.Id = t.TransactionTypeId
    JOIN fa.AssetTransferLine AS l ON l.AssetTransferId = t.Id
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    LEFT JOIN core.Location AS fl ON fl.Id = l.FromLocationId
    LEFT JOIN core.Employee AS fe ON fe.Id = l.FromResponsibleEmployeeId
    LEFT JOIN core.Location AS tl ON tl.Id = COALESCE(l.LocationId, l.FromLocationId)
    LEFT JOIN core.Employee AS te ON te.Id = COALESCE(l.ResponsibleEmployeeId, l.FromResponsibleEmployeeId)
    WHERE t.CompanyId = @CompanyId AND t.Status = 3 AND t.DocumentDate BETWEEN @From AND @To
    ORDER BY t.DocumentDate DESC, t.Id DESC, l.LineNumber;
END;
