CREATE OR ALTER PROCEDURE fa.usp_InUseOperation_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Miscarea sau iesirea din folosinta (02.15 M6 3.2, 3.3): antetul, liniile cu pozitia (articolul, numarul individual, unde era, soldul ei la data
    -- documentului) si primitorul sau tratamentul, comisia si materialele recuperate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Date date = (SELECT DocumentDate FROM fa.InUseOperation WHERE Id = @Id AND CompanyId = @CompanyId);

    SELECT o.Id, o.TransactionTypeId, t.Code AS TransactionCode, t.Behavior, o.Kind, o.Number, o.DocumentDate, o.Status, o.Reason, o.Notes,
           o.RecoveryWarehouseId, o.RecoveryStockDocumentId, o.RecoveryStockNumber, o.ValidatedAt, o.ReversalDate, o.ReversalReason, o.CreatedAt,
           o.CreatedBy, o.RowVersion
    FROM fa.InUseOperation AS o
    JOIN core.TransactionType AS t ON t.Id = o.TransactionTypeId
    WHERE o.Id = @Id AND o.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.InUseRecordId, r.ItemId, i.Code AS ItemCode, i.Name AS ItemName, u.Code AS UomCode, r.IndividualNumber,
           r.EmployeeId AS FromEmployeeId, CASE WHEN fe.Id IS NULL THEN NULL ELSE CONCAT(fe.LastName, N' ', fe.FirstName) END AS FromEmployeeName,
           r.LocationId AS FromLocationId, fl.Name AS FromLocationName, r.CostCenterId AS FromCostCenterId,
           ISNULL(b.Quantity, 0) AS RecordQuantity, ISNULL(b.Value, 0) AS RecordValue, l.Quantity, l.Value,
           l.ToEmployeeId, CASE WHEN te.Id IS NULL THEN NULL ELSE CONCAT(te.LastName, N' ', te.FirstName) END AS ToEmployeeName,
           l.ToLocationId, tl.Name AS ToLocationName, l.ToCostCenterId, c.Name AS ToCostCenterName, l.Condition, l.NewRecordId, l.Treatment,
           l.ChargeEmployeeId, CASE WHEN ce.Id IS NULL THEN NULL ELSE CONCAT(ce.LastName, N' ', ce.FirstName) END AS ChargeEmployeeName,
           l.ChargePartnerId, p.Name AS ChargePartnerName, l.ChargeAmount, l.DueDate, l.DecisionRef, l.Notes
    FROM fa.InUseOperationLine AS l
    JOIN fa.InUseOperation AS o ON o.Id = l.OperationId AND o.CompanyId = @CompanyId
    JOIN fa.InUseRecord AS r ON r.Id = l.InUseRecordId
    JOIN core.Item AS i ON i.Id = r.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    OUTER APPLY (SELECT SUM(m.QuantityDelta) AS Quantity, SUM(m.ValueDelta) AS Value
                 FROM fa.InUseMovement AS m
                 WHERE m.InUseRecordId = r.Id AND m.MovementDate <= @Date
                   AND NOT (m.DocumentId = @Id AND m.DocumentType IN ('FixedAssets.InUseTransfer', 'FixedAssets.InUseReturn', 'FixedAssets.InUseWriteOff')))
        AS b
    LEFT JOIN core.Employee AS fe ON fe.Id = r.EmployeeId
    LEFT JOIN core.Location AS fl ON fl.Id = r.LocationId
    LEFT JOIN core.Employee AS te ON te.Id = l.ToEmployeeId
    LEFT JOIN core.Location AS tl ON tl.Id = l.ToLocationId
    LEFT JOIN core.DimensionValue AS c ON c.Id = l.ToCostCenterId
    LEFT JOIN core.Employee AS ce ON ce.Id = l.ChargeEmployeeId
    LEFT JOIN core.Partner AS p ON p.Id = l.ChargePartnerId
    WHERE l.OperationId = @Id
    ORDER BY l.LineNumber;

    SELECT m.EmployeeId, CONCAT(e.LastName, N' ', e.FirstName) AS EmployeeName, m.IsChairman, m.[Role]
    FROM fa.InUseOperationMember AS m
    JOIN fa.InUseOperation AS o ON o.Id = m.OperationId AND o.CompanyId = @CompanyId
    JOIN core.Employee AS e ON e.Id = m.EmployeeId
    WHERE m.OperationId = @Id
    ORDER BY m.IsChairman DESC, e.LastName, e.FirstName;

    SELECT r.LineNumber, r.ItemVariantId, v.Code AS VariantCode, i.Name AS ItemName, r.Qty, r.UnitPrice, r.Amount
    FROM fa.InUseOperationRecovery AS r
    JOIN fa.InUseOperation AS o ON o.Id = r.OperationId AND o.CompanyId = @CompanyId
    JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    WHERE r.OperationId = @Id
    ORDER BY r.LineNumber;
END;
