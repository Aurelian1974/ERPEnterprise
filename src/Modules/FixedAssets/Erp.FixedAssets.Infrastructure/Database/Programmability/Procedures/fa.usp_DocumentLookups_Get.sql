CREATE OR ALTER PROCEDURE fa.usp_DocumentLookups_Get
    @CompanyId  int
AS
BEGIN
    -- Nomenclatoarele ecranelor de documente ale modulului (02.15 M2 11, pasul M2.7b), citite cu dreptul modulului: tranzactiile active ale
    -- documentelor fa, locatiile, angajatii, centrele de cost si proiectele active ale firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT t.Id, t.Code, t.Name, t.DocumentType, t.Behavior
    FROM core.TransactionType AS t
    WHERE t.DocumentType LIKE 'FixedAssets.%' AND t.IsActive = 1 AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId)
    ORDER BY t.DocumentType, t.SortOrder, t.Code;

    SELECT l.Id, l.Code, l.Name, l.IsInUseStorage
    FROM core.Location AS l
    WHERE l.CompanyId = @CompanyId AND l.IsActive = 1
    ORDER BY l.Code;

    SELECT e.Id, e.EmployeeNo, CONCAT(e.FirstName, N' ', e.LastName) AS Name
    FROM core.Employee AS e
    WHERE e.CompanyId = @CompanyId AND e.IsActive = 1
    ORDER BY e.LastName, e.FirstName;

    SELECT d.Id, d.DimensionType, d.Code, d.Name
    FROM core.DimensionValue AS d
    WHERE d.CompanyId = @CompanyId AND d.IsActive = 1 AND d.DimensionType IN ('COST_CENTER', 'PROJECT')
    ORDER BY d.DimensionType, d.Code;
END;
