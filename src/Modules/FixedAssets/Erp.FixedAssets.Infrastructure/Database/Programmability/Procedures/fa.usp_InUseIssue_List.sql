CREATE OR ALTER PROCEDURE fa.usp_InUseIssue_List
    @CompanyId int,
    @Status    tinyint = NULL,
    @Pending   bit = 0
AS
BEGIN
    -- Lista darilor in folosinta (m6-02); @Pending = 1: lista „De dat in folosinta” (ciornele cu linii fara persoana si fara locatie, 02.15 M6 3.1).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.Number, d.DocumentDate, t.Code AS TransactionCode, d.Status, d.SourceNumber,
           (SELECT COUNT(*) FROM fa.InUseIssueLine AS l WHERE l.InUseIssueId = d.Id) AS LineCount,
           (SELECT COUNT(*) FROM fa.InUseIssueLine AS l WHERE l.InUseIssueId = d.Id AND l.EmployeeId IS NULL AND l.LocationId IS NULL) AS PendingCount,
           (SELECT ISNULL(SUM(l.Amount), 0) FROM fa.InUseIssueLine AS l WHERE l.InUseIssueId = d.Id) AS Amount
    FROM fa.InUseIssue AS d
    JOIN core.TransactionType AS t ON t.Id = d.TransactionTypeId
    WHERE d.CompanyId = @CompanyId
      AND (@Status IS NULL OR d.Status = @Status)
      AND (@Pending = 0 OR (d.Status = 1 AND EXISTS (SELECT 1 FROM fa.InUseIssueLine AS l WHERE l.InUseIssueId = d.Id AND l.EmployeeId IS NULL AND l.LocationId IS NULL)))
    ORDER BY d.DocumentDate DESC, d.Id DESC;
END;
