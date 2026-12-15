CREATE OR ALTER PROCEDURE fa.usp_InUseOperation_Positions
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Pozitiile unei miscari sau iesiri validate, pentru evenimente (ObiectInventarMutat, ObiectInventarScosDinFolosinta): pozitia sursa si unde era,
    -- pozitia noua si primitorul, cantitatea si valoarea liniei, tratamentul lipsei. La lipsa imputata, ToCostCenterId = centrul de cost ales pe linie
    -- pentru venitul din imputare (7581), cand pozitia nu are unul (plan 5.1).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id AS LineId, l.InUseRecordId, l.NewRecordId, r.ItemId, i.Name AS ItemName, r.IndividualNumber, r.EmployeeId AS FromEmployeeId,
           r.LocationId AS FromLocationId, r.CostCenterId AS FromCostCenterId, n.EmployeeId AS ToEmployeeId, n.LocationId AS ToLocationId,
           CASE WHEN l.NewRecordId IS NULL THEN l.ToCostCenterId ELSE n.CostCenterId END AS ToCostCenterId, l.Quantity, ISNULL(l.Value, 0) AS Value, l.Condition, l.Treatment, l.ChargeEmployeeId, l.ChargePartnerId,
           l.ChargeAmount, l.DueDate, l.DecisionRef
    FROM fa.InUseOperationLine AS l
    JOIN fa.InUseOperation AS o ON o.Id = l.OperationId AND o.CompanyId = @CompanyId
    JOIN fa.InUseRecord AS r ON r.Id = l.InUseRecordId
    JOIN core.Item AS i ON i.Id = r.ItemId
    LEFT JOIN fa.InUseRecord AS n ON n.Id = l.NewRecordId
    WHERE l.OperationId = @Id
    ORDER BY l.LineNumber;
END;
