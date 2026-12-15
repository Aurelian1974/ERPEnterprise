CREATE OR ALTER PROCEDURE fa.usp_InUseRecord_List
    @CompanyId  int,
    @AtDate     date,
    @EmployeeId int = NULL,
    @LocationId int = NULL,
    @ItemId     int = NULL,
    @Search     nvarchar(100) = NULL,
    @Skip       int = 0,
    @Take       int = 100
AS
BEGIN
    -- Obiectele in folosinta la o data (m6-01; 02.15 M6 2 regula 2): cantitatea si valoarea din jurnal pana la data, numai pozitiile cu cantitate,
    -- filtrate pe persoana, locatie, articol sau cautare (codul ori denumirea articolului, numarul individual, prefix). Primul set: pagina; al doilea:
    -- numarul pozitiilor si valoarea totala (soldul 8035 al evidentei la data). Plan 5.1, E9: seria pozitiei, afisata si cautata (prefix).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Prefix nvarchar(101) = CASE WHEN NULLIF(LTRIM(RTRIM(@Search)), N'') IS NULL THEN NULL ELSE LTRIM(RTRIM(@Search)) + N'%' END;

    SELECT r.Id, r.ItemId, r.IssueId, r.EmployeeId, r.LocationId, r.CostCenterId, r.IndividualNumber, r.UnitValue, r.IssuedOn, r.PlacedOn, r.SerialNumber,
           SUM(m.QuantityDelta) AS Quantity, SUM(m.ValueDelta) AS Value
    INTO #Rows
    FROM fa.InUseRecord AS r
    JOIN fa.InUseMovement AS m ON m.InUseRecordId = r.Id AND m.MovementDate <= @AtDate
    JOIN core.Item AS i ON i.Id = r.ItemId
    WHERE r.CompanyId = @CompanyId
      AND (@EmployeeId IS NULL OR r.EmployeeId = @EmployeeId)
      AND (@LocationId IS NULL OR r.LocationId = @LocationId)
      AND (@ItemId IS NULL OR r.ItemId = @ItemId)
      AND (@Prefix IS NULL OR i.Code LIKE @Prefix OR i.NameSearch LIKE @Prefix OR r.IndividualNumber LIKE @Prefix OR r.SerialNumberKey LIKE UPPER(@Prefix))
    GROUP BY r.Id, r.ItemId, r.IssueId, r.EmployeeId, r.LocationId, r.CostCenterId, r.IndividualNumber, r.UnitValue, r.IssuedOn, r.PlacedOn, r.SerialNumber
    HAVING SUM(m.QuantityDelta) <> 0;

    SELECT x.Id, x.ItemId, i.Code AS ItemCode, i.Name AS ItemName, u.Code AS UomCode, x.IndividualNumber, x.Quantity, x.UnitValue, x.Value, x.IssuedOn,
           x.PlacedOn, x.EmployeeId, CASE WHEN e.Id IS NULL THEN NULL ELSE CONCAT(e.LastName, N' ', e.FirstName) END AS EmployeeName, x.LocationId,
           l.Name AS LocationName, x.CostCenterId, c.Name AS CostCenterName, x.IssueId, d.Number AS IssueNumber, t.Code AS TransactionCode,
           x.SerialNumber
    FROM #Rows AS x
    JOIN core.Item AS i ON i.Id = x.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    JOIN fa.InUseIssue AS d ON d.Id = x.IssueId
    JOIN core.TransactionType AS t ON t.Id = d.TransactionTypeId
    LEFT JOIN core.Employee AS e ON e.Id = x.EmployeeId
    LEFT JOIN core.Location AS l ON l.Id = x.LocationId
    LEFT JOIN core.DimensionValue AS c ON c.Id = x.CostCenterId
    ORDER BY CASE WHEN e.Id IS NULL THEN 1 ELSE 0 END, e.LastName, e.FirstName, l.Name, i.Name, x.Id
    OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;

    SELECT COUNT(*) AS Total, ISNULL(SUM(Value), 0) AS Value FROM #Rows;
END;
