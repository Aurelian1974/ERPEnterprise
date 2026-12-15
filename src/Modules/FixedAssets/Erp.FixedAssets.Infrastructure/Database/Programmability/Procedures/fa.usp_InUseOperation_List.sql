CREATE OR ALTER PROCEDURE fa.usp_InUseOperation_List
    @CompanyId int,
    @Kind      tinyint = NULL,
    @Status    tinyint = NULL
AS
BEGIN
    -- Miscarile si iesirile din folosinta ale firmei (02.15 M6 3.2, 3.3), pe fel si stare, cele mai noi intai: numarul de linii si cantitatea totala;
    -- valoarea (scrisa la validare) e a documentelor validate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) o.Id, o.Number, o.DocumentDate, t.Code AS TransactionCode, o.Kind, o.Status, o.Reason,
           COUNT(l.Id) AS LineCount, ISNULL(SUM(l.Quantity), 0) AS Quantity, ISNULL(SUM(l.Value), 0) AS Value
    FROM fa.InUseOperation AS o
    JOIN core.TransactionType AS t ON t.Id = o.TransactionTypeId
    LEFT JOIN fa.InUseOperationLine AS l ON l.OperationId = o.Id
    WHERE o.CompanyId = @CompanyId AND (@Kind IS NULL OR o.Kind = @Kind) AND (@Status IS NULL OR o.Status = @Status)
    GROUP BY o.Id, o.Number, o.DocumentDate, t.Code, o.Kind, o.Status, o.Reason
    ORDER BY o.DocumentDate DESC, o.Id DESC;
END;
