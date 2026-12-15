CREATE OR ALTER PROCEDURE core.usp_Employee_Get
    @Id      int,
    @ActorId int
AS
BEGIN
    -- SP-25, exceptie: ecran pe mai multe firme: firmele vin din drepturile actorului (@ActorId, core.fn_UserCompanies), nu dintr-o singura firma.
    -- Fisa minima a angajatului (02.01, 3.4) si contul de utilizator legat, daca exista; nimic daca @ActorId nu are
    -- Core.Employee.View pe firma angajatului (revizia ADM-03, 03.12.2026).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT e.Id, e.CompanyId, c.Name AS CompanyName, e.BranchId, b.Name AS BranchName, e.EmployeeNo, e.FirstName, e.LastName,
           e.Department, e.JobTitle, e.WorkEmail, e.Phone, e.HireDate, e.LeaveDate, e.IsActive, u.Id AS UserId, u.UserName,
           e.CreatedAt, COALESCE(e.ModifiedAt, e.CreatedAt) AS LastChangedAt, COALESCE(mu.DisplayName, cu.DisplayName) AS ModifiedByName,
           e.RowVersion
    FROM core.Employee AS e
    JOIN core.Company AS c ON c.Id = e.CompanyId
    LEFT JOIN core.Branch AS b ON b.Id = e.BranchId
    LEFT JOIN core.[User] AS u ON u.EmployeeId = e.Id
    JOIN core.[User] AS cu ON cu.Id = e.CreatedBy
    LEFT JOIN core.[User] AS mu ON mu.Id = e.ModifiedBy
    WHERE e.Id = @Id
      AND EXISTS (SELECT 1 FROM core.fn_UserCompanies(@ActorId, N'Core.Employee.View') AS f WHERE f.CompanyId = e.CompanyId);
END;
