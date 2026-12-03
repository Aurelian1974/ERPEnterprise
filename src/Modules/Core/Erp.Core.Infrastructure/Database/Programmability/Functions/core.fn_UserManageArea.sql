CREATE OR ALTER FUNCTION core.fn_UserManageArea
(
    @ActorId int
)
RETURNS TABLE
AS
RETURN
    -- Aria administratorului de utilizatori (02.01, 8; revizia ADM-02, 03.12.2026), ca noduri: IsInstallation = 1 (un singur rand,
    -- CompanyId si GroupId NULL) pentru administratorul instalarii (rolul de sistem ADMIN pe instalare); altfel firmele pe care are
    -- Core.User.Manage (GroupId NULL) si grupurile pe care il are el insusi, cu subgrupurile lor (CompanyId NULL).
    WITH Installation AS (
        SELECT CAST(1 AS bit) AS IsInstallation
        WHERE EXISTS (
            SELECT 1
            FROM core.UserRoleAssignment AS a
            JOIN core.Role AS r ON r.Id = a.RoleId
            WHERE a.UserId = @ActorId AND a.CompanyGroupId IS NULL AND a.CompanyId IS NULL AND a.BranchId IS NULL AND a.LocationId IS NULL
              AND r.Code = N'ADMIN' AND r.IsSystem = 1)
    ), OwnGroups AS (
        SELECT DISTINCT a.CompanyGroupId AS Id
        FROM core.UserRoleAssignment AS a
        JOIN core.Role AS r ON r.Id = a.RoleId
        WHERE a.UserId = @ActorId AND a.CompanyGroupId IS NOT NULL
          AND ((r.Code = N'ADMIN' AND r.IsSystem = 1)
               OR EXISTS (SELECT 1 FROM core.RolePermission AS rp JOIN core.Permission AS p ON p.Id = rp.PermissionId
                          WHERE rp.RoleId = a.RoleId AND p.Code = N'Core.User.Manage'))
    ), GroupTree AS (
        SELECT Id FROM OwnGroups
        UNION ALL
        SELECT g.Id FROM core.CompanyGroup AS g JOIN GroupTree AS t ON g.ParentGroupId = t.Id
    )
    SELECT CAST(1 AS bit) AS IsInstallation, CAST(NULL AS int) AS CompanyId, CAST(NULL AS int) AS GroupId FROM Installation
    UNION ALL
    SELECT CAST(0 AS bit), f.CompanyId, CAST(NULL AS int)
    FROM core.fn_UserCompanies(@ActorId, N'Core.User.Manage') AS f
    WHERE NOT EXISTS (SELECT 1 FROM Installation)
    UNION ALL
    SELECT DISTINCT CAST(0 AS bit), CAST(NULL AS int), t.Id
    FROM GroupTree AS t
    WHERE NOT EXISTS (SELECT 1 FROM Installation);
