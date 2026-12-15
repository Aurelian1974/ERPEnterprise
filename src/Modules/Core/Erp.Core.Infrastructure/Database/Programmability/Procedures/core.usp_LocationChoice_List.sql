CREATE OR ALTER PROCEDURE core.usp_LocationChoice_List
    @CompanyId int
AS
BEGIN
    -- Lista de alegere a locatiilor active ale firmei pentru documentele altor module (IOrganizationChoices; 02.15 M6.2). Dreptul il
    -- verifica modulul apelant.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id, l.Code, l.Name
    FROM core.Location AS l
    WHERE l.CompanyId = @CompanyId AND l.IsActive = 1
    ORDER BY l.CodeKey, l.Id;
END;
