CREATE OR ALTER PROCEDURE core.usp_EmployeeChoice_Search
    @CompanyId int,
    @Search    nvarchar(200) = NULL,
    @Take      int = 20
AS
BEGIN
    -- Lista de alegere a angajatilor pentru documentele altor module (IOrganizationChoices; 02.15 M6.2, primitorii bonului de consum):
    -- numai angajatii activi ai firmei, numai Id si numele; cautare prefix SARGable ca in core.usp_Employee_Search. Dreptul il verifica
    -- modulul apelant.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Take) e.Id, CONCAT(e.FirstName, N' ', e.LastName) AS Name
    FROM core.Employee AS e
    WHERE e.CompanyId = @CompanyId
      AND e.IsActive = 1
      AND (@Search IS NULL
            OR e.NameSearch LIKE @Search + N'%'
            OR e.LastNameSearch LIKE @Search + N'%'
            OR e.EmployeeNoKey LIKE UPPER(@Search) + N'%')
    ORDER BY e.LastNameSearch, e.Id
    OPTION (RECOMPILE);
END;
