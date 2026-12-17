CREATE OR ALTER VIEW core.v_UserLoginStatus
AS
-- Starea utilizatorului din Nucleu, citita de autentificare (02.01, 3.4 si 4.6; P1: alte componente vad core doar prin view-uri).
-- CanSignIn = contul e activ, pentru externi inca valabil (ValidFrom..ValidUntil inclusiv, UTC), iar pentru angajati
-- contractul nu a incetat (LeaveDate in viitor). Jobul zilnic doar trece apoi contul pe inactiv (3.4).
-- IsInstallationAdmin = rolul de sistem ADMIN pe toata instalarea: parola lui nu se recupereaza prin e-mail (11.2, R14).
SELECT u.Id AS UserId,
       u.SubjectId,
       u.UserName,
       u.DisplayName,
       u.IsSystem,
       CAST(CASE WHEN u.IsActive = 1
                  AND (u.ValidUntil IS NULL OR u.ValidUntil >= CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date))
                  AND (u.ValidFrom IS NULL OR u.ValidFrom <= CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date))
                  AND (e.LeaveDate IS NULL OR e.LeaveDate > CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date))
                 THEN 1 ELSE 0 END AS bit) AS CanSignIn,
       CAST(CASE WHEN EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a JOIN core.Role AS r ON r.Id = a.RoleId
                              WHERE a.UserId = u.Id AND a.CompanyId IS NULL AND a.CompanyGroupId IS NULL AND r.Code = N'ADMIN' AND r.IsSystem = 1)
                 THEN 1 ELSE 0 END AS bit) AS IsInstallationAdmin
FROM core.[User] AS u
LEFT JOIN core.Employee AS e ON e.Id = u.EmployeeId;
