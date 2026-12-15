CREATE OR ALTER PROCEDURE fa.usp_AssetCommissioning_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- PIF-ul (ecranul m2-06): antetul, fisele cu intrarea din care vin si constatarea, comisia, regimurile fiselor cu luna de inceput.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.TransactionTypeId, t.Code AS TransactionCode, c.Number, c.CommissioningDate, c.IsAutomatic, c.Status, c.Notes, c.ValidatedAt,
           c.ReversalDate, c.ReversalReason, c.CreatedAt, c.CreatedBy, c.RowVersion
    FROM fa.AssetCommissioning AS c
    JOIN core.TransactionType AS t ON t.Id = c.TransactionTypeId
    WHERE c.Id = @Id AND c.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.AssetId, a.InventoryNumber, a.Name AS AssetName, a.Status AS AssetStatus, l.SourceDocumentType, l.SourceDocumentId,
           l.SourceLineId, COALESCE(i.Number, r.Number) AS IntakeNumber, l.Finding, l.Observations, l.CustodyId
    FROM fa.AssetCommissioningLine AS l
    JOIN fa.AssetCommissioning AS c ON c.Id = l.AssetCommissioningId AND c.CompanyId = @CompanyId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    LEFT JOIN fa.AssetIntake AS i ON i.Id = l.SourceDocumentId AND l.SourceDocumentType = 'FixedAssets.AssetIntake'
    LEFT JOIN fa.AssetRestructure AS r ON r.Id = l.SourceDocumentId AND l.SourceDocumentType = 'FixedAssets.AssetRestructure'
    WHERE l.AssetCommissioningId = @Id
    ORDER BY l.LineNumber;

    SELECT m.EmployeeId, CONCAT(e.LastName, N' ', e.FirstName) AS EmployeeName, m.IsChairman, m.[Role]
    FROM fa.AssetCommissioningMember AS m
    JOIN fa.AssetCommissioning AS c ON c.Id = m.AssetCommissioningId AND c.CompanyId = @CompanyId
    JOIN core.Employee AS e ON e.Id = m.EmployeeId
    WHERE m.AssetCommissioningId = @Id
    ORDER BY m.IsChairman DESC, e.LastName, e.FirstName;

    SELECT b.AssetId, b.BookCode, b.DepreciationStart
    FROM fa.AssetBook AS b
    JOIN fa.AssetCommissioningLine AS l ON l.AssetId = b.AssetId AND l.AssetCommissioningId = @Id
    JOIN fa.AssetCommissioning AS c ON c.Id = l.AssetCommissioningId AND c.CompanyId = @CompanyId
    ORDER BY b.AssetId, b.BookCode;
END;
