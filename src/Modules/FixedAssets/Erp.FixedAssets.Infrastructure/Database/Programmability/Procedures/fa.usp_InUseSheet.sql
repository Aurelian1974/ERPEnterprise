CREATE OR ALTER PROCEDURE fa.usp_InUseSheet
    @CompanyId   int,
    @EmployeeId  int = NULL,
    @LocationId  int = NULL,
    @AtDate      date,
    @FromDate    date = NULL
AS
BEGIN
    -- Fisa obiectelor de inventar pe persoana sau pe locatie (02.15 M6 3.4, pasul M6.5; m6-03; M6-A7): pozitiile la data din jurnal (cantitatea si
    -- valoarea pana la data, deci si cele restituite ulterior), cu ultima confirmare a primirii; miscarile pozitiilor persoanei sau locatiei intre
    -- @FromDate si data; antetul (numele persoanei, al locatiei). Cu persoana, locatia doar filtreaza; fara persoana, toate pozitiile locatiei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.ItemId, r.IssueId, r.EmployeeId, r.LocationId, r.CostCenterId, r.IndividualNumber, r.UnitValue, r.IssuedOn, r.PlacedOn,
           SUM(m.QuantityDelta) AS Quantity, SUM(m.ValueDelta) AS Value
    INTO #Rows
    FROM fa.InUseRecord AS r
    JOIN fa.InUseMovement AS m ON m.InUseRecordId = r.Id AND m.MovementDate <= @AtDate
    WHERE r.CompanyId = @CompanyId
      AND (@EmployeeId IS NULL OR r.EmployeeId = @EmployeeId)
      AND (@LocationId IS NULL OR r.LocationId = @LocationId)
    GROUP BY r.Id, r.ItemId, r.IssueId, r.EmployeeId, r.LocationId, r.CostCenterId, r.IndividualNumber, r.UnitValue, r.IssuedOn, r.PlacedOn
    HAVING SUM(m.QuantityDelta) <> 0;

    SELECT x.Id, x.ItemId, i.Code AS ItemCode, i.Name AS ItemName, u.Code AS UomCode, x.IndividualNumber, x.Quantity, x.UnitValue, x.Value, x.IssuedOn,
           x.PlacedOn, x.EmployeeId, CASE WHEN e.Id IS NULL THEN NULL ELSE CONCAT(e.LastName, N' ', e.FirstName) END AS EmployeeName, x.LocationId,
           l.Name AS LocationName, d.Number AS IssueNumber, t.Code AS TransactionCode, c.ConfirmedOn AS LastConfirmedOn
    FROM #Rows AS x
    JOIN core.Item AS i ON i.Id = x.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    JOIN fa.InUseIssue AS d ON d.Id = x.IssueId
    JOIN core.TransactionType AS t ON t.Id = d.TransactionTypeId
    LEFT JOIN core.Employee AS e ON e.Id = x.EmployeeId
    LEFT JOIN core.Location AS l ON l.Id = x.LocationId
    OUTER APPLY (SELECT TOP (1) k.ConfirmedOn FROM fa.InUseReceiptConfirmation AS k
                 WHERE k.InUseRecordId = x.Id AND k.ConfirmedOn <= @AtDate ORDER BY k.ConfirmedOn DESC, k.Id DESC) AS c
    ORDER BY i.Name, x.IndividualNumber, x.Id;

    SELECT m.MovementDate, m.MovementType, r.Id AS InUseRecordId, i.Name AS ItemName, r.IndividualNumber, m.QuantityDelta AS Quantity,
           m.ValueDelta AS Value, COALESCE(d.Number, o.Number) AS DocumentNumber, COALESCE(td.Code, tob.Code) AS TransactionCode
    FROM fa.InUseMovement AS m
    JOIN fa.InUseRecord AS r ON r.Id = m.InUseRecordId
    JOIN core.Item AS i ON i.Id = r.ItemId
    LEFT JOIN fa.InUseIssue AS d ON m.DocumentType = 'FixedAssets.InUseIssue' AND d.Id = m.DocumentId
    LEFT JOIN core.TransactionType AS td ON td.Id = d.TransactionTypeId
    LEFT JOIN fa.InUseOperation AS o ON m.DocumentType IN ('FixedAssets.InUseTransfer', 'FixedAssets.InUseReturn', 'FixedAssets.InUseWriteOff')
                                       AND o.Id = m.DocumentId
    LEFT JOIN core.TransactionType AS tob ON tob.Id = o.TransactionTypeId
    WHERE r.CompanyId = @CompanyId
      AND (@EmployeeId IS NULL OR r.EmployeeId = @EmployeeId)
      AND (@LocationId IS NULL OR r.LocationId = @LocationId)
      AND m.MovementDate <= @AtDate AND (@FromDate IS NULL OR m.MovementDate >= @FromDate)
    ORDER BY m.MovementDate, m.Id;

    SELECT (SELECT CONCAT(e.LastName, N' ', e.FirstName) FROM core.Employee AS e WHERE e.Id = @EmployeeId AND e.CompanyId = @CompanyId) AS EmployeeName,
           (SELECT l.Name FROM core.Location AS l WHERE l.Id = @LocationId AND l.CompanyId = @CompanyId) AS LocationName;
END;
