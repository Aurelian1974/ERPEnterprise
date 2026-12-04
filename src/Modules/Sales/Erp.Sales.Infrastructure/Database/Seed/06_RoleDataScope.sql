-- Vizibilitatea pe portofoliu a rolurilor livrate (02.03, V1 8, V3 8): seful de vanzari, operatorul de facturare, contabilul de clienti si operatorul de comenzi vad toti clientii
-- firmei; key account, agentul de teren si telesales doar portofoliul lor (seful de echipa vede echipa, V1 3.7). Doar insereaza (MIG-06): scopul
-- schimbat de client ramane.
MERGE sales.RoleDataScope AS t
USING (
    SELECT r.Id AS RoleId, v.Scope
    FROM (VALUES (N'SEF_VANZARI', 1), (N'OPERATOR_FACTURARE', 1), (N'CONTABIL_CLIENTI', 1), (N'OPERATOR_COMENZI', 1), (N'KEY_ACCOUNT', 3), (N'AGENT_VANZARI', 3), (N'TELESALES', 3))
        AS v (Code, Scope)
    JOIN core.Role AS r ON r.Code = v.Code
) AS s ON t.RoleId = s.RoleId
WHEN NOT MATCHED BY TARGET THEN
    INSERT (RoleId, Scope, CreatedBy) VALUES (s.RoleId, s.Scope, 1);
