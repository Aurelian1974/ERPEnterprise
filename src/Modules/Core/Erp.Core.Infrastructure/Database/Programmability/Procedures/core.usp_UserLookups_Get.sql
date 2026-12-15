CREATE OR ALTER PROCEDURE core.usp_UserLookups_Get
    @ActorId int
AS
BEGIN
    -- SP-25, exceptie: ecran pe mai multe firme: firmele vin din drepturile actorului (@ActorId, core.fn_UserCompanies), nu dintr-o singura firma.
    -- Listele fisei utilizatorului (02.01, 11): rolurile, firmele active si responsabilii interni posibili pentru externi
    -- (utilizatori activi angajati sau conturi de sistem, fara contul tehnic „system”). Firmele, grupurile, punctele de lucru si
    -- locatiile sunt cele din aria lui @ActorId (core.fn_UserManageArea; revizia ADM-02); ultimul rezultat spune daca poate atribui
    -- roluri pe toata instalarea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Area TABLE (IsInstallation bit NOT NULL, CompanyId int NULL, GroupId int NULL);
    INSERT INTO @Area (IsInstallation, CompanyId, GroupId) SELECT IsInstallation, CompanyId, GroupId FROM core.fn_UserManageArea(@ActorId);
    DECLARE @All bit = CASE WHEN EXISTS (SELECT 1 FROM @Area WHERE IsInstallation = 1) THEN 1 ELSE 0 END;

    SELECT Id, Code, Name, IsSystem
    FROM core.Role
    ORDER BY CASE WHEN IsSystem = 1 THEN 0 ELSE 1 END, Name;

    SELECT Id, Code, Name
    FROM core.Company AS c
    WHERE c.IsActive = 1 AND (@All = 1 OR EXISTS (SELECT 1 FROM @Area AS a WHERE a.CompanyId = c.Id))
    ORDER BY c.Name;

    SELECT Id, DisplayName
    FROM core.[User]
    WHERE IsActive = 1 AND Id <> 1 AND (IsEmployee = 1 OR IsSystem = 1)
    ORDER BY NameSearch, Id;

    -- Nodurile pe care se atribuie un rol (21.11.2026): grupurile, punctele de lucru si locatiile active ale firmelor active.
    SELECT g.Id, g.Name, g.ParentGroupId
    FROM core.CompanyGroup AS g
    WHERE g.IsActive = 1 AND (@All = 1 OR EXISTS (SELECT 1 FROM @Area AS a WHERE a.GroupId = g.Id))
    ORDER BY g.Name;

    SELECT b.Id, b.CompanyId, b.Name
    FROM core.Branch AS b
    JOIN core.Company AS c ON c.Id = b.CompanyId AND c.IsActive = 1
    WHERE b.IsActive = 1 AND (@All = 1 OR EXISTS (SELECT 1 FROM @Area AS a WHERE a.CompanyId = b.CompanyId))
    ORDER BY b.Name;

    SELECT l.Id, l.CompanyId, l.BranchId, l.Name
    FROM core.Location AS l
    JOIN core.Company AS c ON c.Id = l.CompanyId AND c.IsActive = 1
    WHERE l.IsActive = 1 AND (@All = 1 OR EXISTS (SELECT 1 FROM @Area AS a WHERE a.CompanyId = l.CompanyId))
    ORDER BY l.Name;

    SELECT @All AS CanAssignInstallation;
END;
