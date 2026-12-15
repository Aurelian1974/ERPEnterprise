CREATE OR ALTER PROCEDURE fa.usp_AssetCommissioning_List
    @CompanyId  int,
    @Status     tinyint = NULL,
    @DateFrom   date = NULL,
    @DateTo     date = NULL
AS
BEGIN
    -- PIF-urile firmei (02.15 M2 3.7), cele mai noi intai, cu numarul de fise si presedintele comisiei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Number, c.CommissioningDate, t.Code AS TransactionCode, c.Status, c.IsAutomatic,
           (SELECT COUNT(*) FROM fa.AssetCommissioningLine AS l WHERE l.AssetCommissioningId = c.Id) AS AssetCount,
           (SELECT CONCAT(e.LastName, N' ', e.FirstName) FROM fa.AssetCommissioningMember AS m JOIN core.Employee AS e ON e.Id = m.EmployeeId
            WHERE m.AssetCommissioningId = c.Id AND m.IsChairman = 1) AS ChairmanName
    FROM fa.AssetCommissioning AS c
    JOIN core.TransactionType AS t ON t.Id = c.TransactionTypeId
    WHERE c.CompanyId = @CompanyId
      AND (@Status IS NULL OR c.Status = @Status)
      AND (@DateFrom IS NULL OR c.CommissioningDate >= @DateFrom)
      AND (@DateTo IS NULL OR c.CommissioningDate <= @DateTo)
    ORDER BY c.CommissioningDate DESC, c.Id DESC;
END;
