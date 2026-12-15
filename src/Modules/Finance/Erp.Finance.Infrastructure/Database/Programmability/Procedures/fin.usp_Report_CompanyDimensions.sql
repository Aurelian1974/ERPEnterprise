CREATE OR ALTER PROCEDURE fin.usp_Report_CompanyDimensions
    @UserId      int,
    @Permission  nvarchar(100)
AS
BEGIN
    -- SP-25, exceptie: ecran pe mai multe firme: firmele vin din drepturile actorului (@ActorId, core.fn_UserCompanies), nu dintr-o singura firma.
    -- Firmele pe care utilizatorul poate rula rapoarte (C5.1b, coloanele pe firme): firmele active la care are dreptul (core.fn_UserCompanies),
    -- cu codul si denumirea; apoi dimensiunile lor (filtrele CC=, PR= ale formulelor, pe firma coloanei).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT c.Id, c.Code, c.Name FROM core.fn_UserCompanies(@UserId, @Permission) AS u JOIN core.Company AS c ON c.Id = u.CompanyId AND c.IsActive = 1
    ORDER BY c.Name;
    SELECT d.CompanyId, d.Id, d.DimensionType, d.Code FROM core.DimensionValue AS d
    JOIN core.fn_UserCompanies(@UserId, @Permission) AS u ON u.CompanyId = d.CompanyId
    WHERE d.DimensionType IN ('COST_CENTER', 'PROJECT');
END;
