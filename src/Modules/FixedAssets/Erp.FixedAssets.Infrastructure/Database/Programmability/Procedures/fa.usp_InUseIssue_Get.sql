CREATE OR ALTER PROCEDURE fa.usp_InUseIssue_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Darea in folosinta (m6-02): antetul, liniile cu articolul si primitorul, apoi pozitiile create la validare (cu cantitatea si valoarea curenta).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.TransactionTypeId, t.Code AS TransactionCode, t.Behavior, d.Number, d.DocumentDate, d.SourceStockIssueId, d.SourceNumber,
           d.PostsOffBalance, d.Status, d.Notes, d.ValidatedAt, d.ReversalDate, d.ReversalReason, d.CreatedAt, d.CreatedBy, d.RowVersion
    FROM fa.InUseIssue AS d
    JOIN core.TransactionType AS t ON t.Id = d.TransactionTypeId
    WHERE d.Id = @Id AND d.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.SourceLineId, l.ItemId, i.Code AS ItemCode, i.Name AS ItemName, l.ItemVariantId, u.Code AS UomCode, l.Quantity, l.UnitValue,
           l.Amount, l.EmployeeId, CASE WHEN e.Id IS NULL THEN NULL ELSE CONCAT(e.LastName, N' ', e.FirstName) END AS EmployeeName, l.LocationId,
           x.Name AS LocationName, l.CostCenterId, c.Name AS CostCenterName, l.Notes, l.PlacedOn
    FROM fa.InUseIssueLine AS l
    JOIN fa.InUseIssue AS d ON d.Id = l.InUseIssueId AND d.CompanyId = @CompanyId
    JOIN core.Item AS i ON i.Id = l.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    LEFT JOIN core.Employee AS e ON e.Id = l.EmployeeId
    LEFT JOIN core.Location AS x ON x.Id = l.LocationId
    LEFT JOIN core.DimensionValue AS c ON c.Id = l.CostCenterId
    WHERE l.InUseIssueId = @Id
    ORDER BY l.LineNumber;

    SELECT r.Id, r.IssueLineId, r.IndividualNumber, ISNULL(b.Quantity, 0) AS Quantity, ISNULL(b.Value, 0) AS Value
    FROM fa.InUseRecord AS r
    LEFT JOIN fa.vw_InUseBalance AS b WITH (NOEXPAND) ON b.InUseRecordId = r.Id
    WHERE r.IssueId = @Id AND r.CompanyId = @CompanyId AND r.ParentRecordId IS NULL
    ORDER BY r.Id;
END;
