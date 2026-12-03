-- Rolurile de sistem ale Vanzarilor si permisiunile lor (02.03, V1 8). Rolurile se creeaza daca lipsesc; legaturile se adauga doar daca lipsesc
-- (MIG-06). SEF_VANZARI si AGENT_VANZARI (agentul de teren) sunt definite de Stocuri, al caror seed ruleaza inaintea acestuia (ModuleOrder); aici
-- primesc doar drepturile din Vanzari. GESTIONAR si SEF_DEPOZIT (Stocuri) primesc consultarea conditiilor, pentru punctele de livrare.
-- ADMIN primeste toate permisiunile Sales, AUDITOR consultarea.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.Role AS target
USING (VALUES
    (N'KEY_ACCOUNT',        N'Key account',          N'Clienții din portofoliu (lanțuri de retail): condiții, catalogul clientului, expunerea.'),
    (N'TELESALES',          N'Telesales',            N'Comenzile clienților din portofoliu, preluate telefonic.'),
    (N'OPERATOR_FACTURARE', N'Operator facturare',   N'Emiterea facturilor; consultarea condițiilor și catalogul clienților.'),
    (N'CONTABIL_CLIENTI',   N'Contabil clienți',     N'Consultarea configurării Vânzărilor, expunerea și creditul clienților.')
) AS source (Code, Name, Description)
ON target.Code = source.Code
WHEN MATCHED AND target.IsSystem = 1 AND (target.Name <> source.Name OR ISNULL(target.Description, N'') <> source.Description) THEN
    UPDATE SET Name = source.Name, Description = source.Description, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, Description, IsSystem, CreatedBy)
    VALUES (source.Code, source.Name, source.Description, 1, 1);

WITH RoleMap (RoleCode, PermissionCode) AS (
    SELECT N'ADMIN', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Sales'
    UNION ALL
    SELECT N'SEF_VANZARI', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Sales'
    UNION ALL
    SELECT N'AUDITOR', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Sales' AND p.Code LIKE N'%.View'
    UNION ALL
    SELECT RoleCode, PermissionCode FROM (VALUES
        (N'KEY_ACCOUNT',        N'Sales.CustomerTerms.View'),
        (N'KEY_ACCOUNT',        N'Sales.Credit.ViewExposure'),
        (N'KEY_ACCOUNT',        N'Sales.CustomerItem.Manage'),
        (N'AGENT_VANZARI',      N'Sales.CustomerTerms.View'),
        (N'AGENT_VANZARI',      N'Sales.Credit.ViewExposure'),
        (N'AGENT_VANZARI',      N'Sales.CustomerItem.Manage'),
        (N'TELESALES',          N'Sales.CustomerTerms.View'),
        (N'TELESALES',          N'Sales.Credit.ViewExposure'),
        (N'TELESALES',          N'Sales.CustomerItem.Manage'),
        (N'OPERATOR_FACTURARE', N'Sales.CustomerTerms.View'),
        (N'OPERATOR_FACTURARE', N'Sales.CustomerItem.Manage'),
        (N'GESTIONAR',          N'Sales.CustomerTerms.View'),
        (N'SEF_DEPOZIT',        N'Sales.CustomerTerms.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.CustomerTerms.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.Credit.ViewExposure')
    ) AS fixed (RoleCode, PermissionCode)
)
INSERT INTO core.RolePermission (RoleId, PermissionId)
SELECT r.Id, p.Id
FROM RoleMap AS m
JOIN core.Role AS r ON r.Code = m.RoleCode AND r.IsSystem = 1
JOIN core.Permission AS p ON p.Code = m.PermissionCode
WHERE NOT EXISTS (SELECT 1 FROM core.RolePermission AS rp WHERE rp.RoleId = r.Id AND rp.PermissionId = p.Id);
