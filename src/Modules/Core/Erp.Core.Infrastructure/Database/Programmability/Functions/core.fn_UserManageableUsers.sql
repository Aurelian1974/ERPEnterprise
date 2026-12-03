CREATE OR ALTER FUNCTION core.fn_UserManageableUsers
(
    @ActorId int
)
RETURNS TABLE
AS
RETURN
    -- Utilizatorii din aria administratorului (core.fn_UserManageArea; revizia ADM-02, 03.12.2026): toti, pentru administratorul
    -- instalarii; altfel cei fara rol pe instalare si cu toate rolurile pe firmele lui (cei fara niciun rol inclusi, ca sa le poata
    -- atribui roluri). Fara contul tehnic „system” (Id = 1). Lista, fisa si actiunile pe utilizatori folosesc aceeasi arie.
    SELECT u.Id AS UserId
    FROM core.[User] AS u
    WHERE u.Id <> 1
      AND (EXISTS (SELECT 1 FROM core.fn_UserManageArea(@ActorId) AS i WHERE i.IsInstallation = 1)
           OR (NOT EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a
                           WHERE a.UserId = u.Id AND a.CompanyGroupId IS NULL AND a.CompanyId IS NULL AND a.BranchId IS NULL AND a.LocationId IS NULL)
               AND NOT EXISTS (SELECT 1
                               FROM core.fn_AssignmentScope(u.Id) AS s
                               WHERE NOT EXISTS (SELECT 1 FROM core.fn_UserManageArea(@ActorId) AS m WHERE m.CompanyId = s.CompanyId))));
