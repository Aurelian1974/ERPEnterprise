CREATE OR ALTER PROCEDURE fa.usp_AssetCount_List
    @CompanyId  int,
    @Status     tinyint = NULL
AS
BEGIN
    -- Lista inventarelor (02.15 M7 3.1; pasul M7.1; ecranul m7-01), cele mai noi intai, cu progresul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Number, t.Code AS TransactionCode, c.CountDate, c.DueDate, c.Status,
           (SELECT COUNT(*) FROM fa.AssetCountLine WHERE AssetCountId = c.Id) AS Lines,
           (SELECT COUNT(*) FROM fa.AssetCountLine WHERE AssetCountId = c.Id AND (ScannedAt IS NOT NULL OR FoundQuantity IS NOT NULL)) AS Checked
    FROM fa.AssetCount AS c
    JOIN core.TransactionType AS t ON t.Id = c.TransactionTypeId
    WHERE c.CompanyId = @CompanyId AND (@Status IS NULL OR c.Status = @Status)
    ORDER BY c.CountDate DESC, c.Id DESC;
END;
