CREATE OR ALTER PROCEDURE core.usp_EmployeeLookups_Get
    @ActorId int
AS
BEGIN
    -- SP-25, exceptie: ecran pe mai multe firme: firmele vin din drepturile actorului (@ActorId, core.fn_UserCompanies), nu dintr-o singura firma.
    -- Listele fisei angajatului (02.01, 3.4): firmele active pe care @ActorId are Core.Employee.View si punctele lor de lucru active
    -- (revizia ADM-03, 03.12.2026).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    CREATE TABLE #Companies (Id int NOT NULL PRIMARY KEY);
    INSERT INTO #Companies (Id) SELECT CompanyId FROM core.fn_UserCompanies(@ActorId, N'Core.Employee.View');

    SELECT c.Id, c.Code, c.Name
    FROM core.Company AS c
    JOIN #Companies AS v ON v.Id = c.Id
    WHERE c.IsActive = 1
    ORDER BY c.Name;

    SELECT b.Id, b.CompanyId, b.Name
    FROM core.Branch AS b
    JOIN core.Company AS c ON c.Id = b.CompanyId
    JOIN #Companies AS v ON v.Id = c.Id
    WHERE b.IsActive = 1 AND c.IsActive = 1
    ORDER BY b.Name;
END;
