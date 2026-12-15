CREATE OR ALTER PROCEDURE core.usp_User_EnsureManageable
    @ActorId     int,
    @TargetId    int = NULL,
    @Assignments core.UserRoleAssignmentList READONLY,
    @CheckAssignments bit = 0
AS
BEGIN
    -- SP-25, exceptie: ecran pe mai multe firme: firmele vin din drepturile actorului (@ActorId, core.fn_UserCompanies), nu dintr-o singura firma.
    -- Aria administratorului de utilizatori (02.01, 8; revizia ADM-02, 03.12.2026; core.fn_UserManageArea): Core.User.Manage se
    -- verifica pe firma curenta, dar utilizatorii si rolurile lor tin de instalare. Administratorul instalarii administreaza pe oricine;
    -- ceilalti doar utilizatorii din aria lor (core.fn_UserManageableUsers, @TargetId) si atribuiri pe firmele lor (cu punctele de lucru
    -- si locatiile lor) sau pe grupurile lor, niciodata pe instalare (@Assignments, cu @CheckAssignments = 1).
    -- Altfel 50038: s-ar putea acorda singuri, printr-un cont nou sau preluat, drepturi pe care nu le au.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Area TABLE (IsInstallation bit NOT NULL, CompanyId int NULL, GroupId int NULL);
    INSERT INTO @Area (IsInstallation, CompanyId, GroupId) SELECT IsInstallation, CompanyId, GroupId FROM core.fn_UserManageArea(@ActorId);
    IF EXISTS (SELECT 1 FROM @Area WHERE IsInstallation = 1)
        RETURN;

    IF @TargetId IS NOT NULL
    BEGIN
        IF EXISTS (SELECT 1 FROM core.UserRoleAssignment
                   WHERE UserId = @TargetId AND CompanyGroupId IS NULL AND CompanyId IS NULL AND BranchId IS NULL AND LocationId IS NULL)
            THROW 50038, N'Utilizatorul este administrator al instalării; îl poate administra doar un administrator al instalării.', 1;

        IF NOT EXISTS (SELECT 1 FROM core.fn_UserManageableUsers(@ActorId) WHERE UserId = @TargetId)
            THROW 50038, N'Utilizatorul are roluri pe firme pe care nu le administrați; îl poate administra doar un administrator al acelor firme.', 1;
    END;

    IF @CheckAssignments = 1
    BEGIN
        IF EXISTS (SELECT 1 FROM @Assignments WHERE CompanyGroupId IS NULL AND CompanyId IS NULL AND BranchId IS NULL AND LocationId IS NULL)
            THROW 50038, N'Doar un administrator al instalării atribuie roluri pe toată instalarea.', 1;

        -- Firma atribuirii: cea data sau a punctului de lucru / locatiei.
        IF EXISTS (
            SELECT 1
            FROM @Assignments AS x
            LEFT JOIN core.Branch AS b ON b.Id = x.BranchId
            LEFT JOIN core.Location AS l ON l.Id = x.LocationId
            WHERE x.CompanyGroupId IS NULL
              AND NOT EXISTS (SELECT 1 FROM @Area AS m WHERE m.CompanyId = COALESCE(b.CompanyId, l.CompanyId, x.CompanyId)))
            THROW 50038, N'Puteți atribui roluri doar pe firmele pe care le administrați.', 1;

        IF EXISTS (SELECT 1 FROM @Assignments AS x
                   WHERE x.CompanyGroupId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM @Area AS g WHERE g.GroupId = x.CompanyGroupId))
            THROW 50038, N'Puteți atribui roluri pe un grup doar dacă administrați utilizatorii întregului grup.', 1;
    END;
END;
