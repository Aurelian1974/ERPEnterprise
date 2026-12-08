-- Rolurile Nucleului si permisiunile Integrarilor (02.14, 8): ADMIN toate, AUDITOR consultarea. Contabilul-sef (Finante) si operatorul de facturare
-- (Vanzari) primesc drepturile Intg din seed-ul modulelor lor, care ruleaza dupa acesta (ModuleOrder). Legaturile se adauga doar daca lipsesc (MIG-06).
SET NOCOUNT ON;
SET XACT_ABORT ON;

WITH RoleMap (RoleCode, PermissionCode) AS (
    SELECT N'ADMIN', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Intg'
    UNION ALL
    SELECT N'AUDITOR', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Intg' AND p.Code LIKE N'%.View'
)
INSERT INTO core.RolePermission (RoleId, PermissionId)
SELECT r.Id, p.Id
FROM RoleMap AS m
JOIN core.Role AS r ON r.Code = m.RoleCode AND r.IsSystem = 1
JOIN core.Permission AS p ON p.Code = m.PermissionCode
WHERE NOT EXISTS (SELECT 1 FROM core.RolePermission AS rp WHERE rp.RoleId = r.Id AND rp.PermissionId = p.Id);
