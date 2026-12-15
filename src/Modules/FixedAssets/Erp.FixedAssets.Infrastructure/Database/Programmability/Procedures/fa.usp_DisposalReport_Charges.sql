CREATE OR ALTER PROCEDURE fa.usp_DisposalReport_Charges
    @CompanyId   int,
    @From        date,
    @To          date,
    @EmployeeId  int = NULL
AS
BEGIN
    -- Imputarile (02.15 M5 10; pasul M5.7): lipsurile imputate din iesirile IMF-LIP validate (nestornate) in perioada, pe persoana (angajatul sau
    -- tertul), cu suma (fara TVA), scadenta si actul de imputare. Incasarea sau retinerea nu se urmaresc aici (Finante, 02.11).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id AS DisposalId, d.Number, d.DocumentDate, c.AssetId, a.InventoryNumber, a.Name, c.EmployeeId,
           CASE WHEN e.Id IS NULL THEN p.Name ELSE CONCAT(e.LastName, N' ', e.FirstName) END AS PersonName,
           CAST(CASE WHEN c.EmployeeId IS NULL THEN 0 ELSE 1 END AS bit) AS IsEmployee, c.Amount, c.DueDate, c.DecisionRef
    FROM fa.AssetDisposalCharge AS c
    JOIN fa.AssetDisposal AS d ON d.Id = c.AssetDisposalId
    JOIN fa.Asset AS a ON a.Id = c.AssetId
    LEFT JOIN core.Employee AS e ON e.Id = c.EmployeeId
    LEFT JOIN core.Partner AS p ON p.Id = c.PartnerId
    WHERE d.CompanyId = @CompanyId AND d.Status = 3 AND c.Treatment = 1 AND d.DocumentDate >= @From AND d.DocumentDate <= @To
      AND (@EmployeeId IS NULL OR c.EmployeeId = @EmployeeId)
    ORDER BY PersonName, d.DocumentDate, d.Id;
END;
