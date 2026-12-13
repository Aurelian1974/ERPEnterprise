-- Rolurile de sistem ale Mijloacelor fixe si permisiunile M1 (02.15 M1 8). Rolurile se creeaza daca lipsesc; legaturile se adauga doar daca lipsesc (MIG-06).
-- Rolurile altor module (CONTABIL_SEF, DIRECTOR_ECONOMIC ale Finantelor si Vanzarilor; MEMBRU_COMISIE al Stocurilor) sunt definite de modulele lor, al
-- caror seed ruleaza inaintea acestuia (ModuleOrder); aici primesc doar drepturile de vedere. ADMIN primeste toate permisiunile modulului, AUDITOR vederea.
-- Permisiunile documentelor (M2–M7) se leaga de roluri odata cu partea care le adauga; rolurile celorlalte module le primesc din plan 5.1.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.Role AS target
USING (VALUES
    (N'CONTABIL_MF',       N'Contabil mijloace fixe',  N'Configurarea mijloacelor fixe și documentele de intrare, amortizare, operații și ieșire, fără aprobări.'),
    (N'ADMIN_PATRIMONIU',  N'Administrator patrimoniu', N'Fișele, transferurile, obiectele în folosință, inventarierea și etichetele, fără valori contabile și fără configurare.'),
    (N'SEF_ADMINISTRATIV', N'Șef administrativ',       N'Aprobările de ieșire și casare a mijloacelor fixe și vederea tuturor bunurilor.'),
    (N'RESP_LOC',          N'Responsabil de loc',      N'Bunurile și obiectele în folosință atribuite lui; confirmă primirea.'),
    -- Rolul oricarui angajat (decizia responsabilului proiectului, 13.12.2026, plan 5.3 punctul 7): numai confirmarea primirii proprii, ca dovada.
    (N'ANGAJAT',           N'Angajat',                 N'Confirmă primirea obiectelor de inventar date lui („Bunurile mele”); nimic altceva.')
) AS source (Code, Name, Description)
ON target.Code = source.Code
WHEN MATCHED AND target.IsSystem = 1 AND (target.Name <> source.Name OR ISNULL(target.Description, N'') <> source.Description) THEN
    UPDATE SET Name = source.Name, Description = source.Description, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, Description, IsSystem, CreatedBy)
    VALUES (source.Code, source.Name, source.Description, 1, 1);

WITH RoleMap (RoleCode, PermissionCode) AS (
    SELECT N'ADMIN', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'FixedAssets'
    UNION ALL
    -- Aprobarea iesirilor e a Sefului administrativ (M5 8), nu a contabilului.
    -- Scanarea e a comisiei, nu a contabilului (M7 8).
    SELECT N'CONTABIL_MF', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'FixedAssets'
        AND p.Code NOT IN (N'FixedAssets.Disposal.Approve', N'FixedAssets.Count.Scan')
    UNION ALL
    SELECT N'AUDITOR', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'FixedAssets' AND p.Code LIKE N'%.View'
    UNION ALL
    SELECT RoleCode, PermissionCode FROM (VALUES
        (N'CONTABIL_SEF',      N'FixedAssets.Configuration.View'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.Configuration.View'),
        (N'SEF_ADMINISTRATIV', N'FixedAssets.Configuration.View'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Nomenclature.Manage'),
        (N'CONTABIL_SEF',      N'FixedAssets.Asset.View'),
        (N'CONTABIL_SEF',      N'FixedAssets.Asset.ViewValues'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.Asset.View'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.Asset.ViewValues'),
        (N'SEF_ADMINISTRATIV', N'FixedAssets.Asset.View'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Asset.View'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Asset.EditDescriptive'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Commissioning.Manage'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Label.Print'),
        (N'RESP_LOC',          N'FixedAssets.Asset.View'),
        (N'CONTABIL_SEF',      N'FixedAssets.Depreciation.View'),
        (N'CONTABIL_SEF',      N'FixedAssets.Depreciation.Reverse'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.UsageReading.Enter'),
        -- M4 (M4 8): bonul de mișcare, primirea, conservarea și ciorna restructurării.
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Transfer.Create'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Transfer.Validate'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Transfer.ConfirmReceipt'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Conservation.Manage'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Restructure.Create'),
        (N'SEF_ADMINISTRATIV', N'FixedAssets.Transfer.Create'),
        (N'SEF_ADMINISTRATIV', N'FixedAssets.Transfer.Validate'),
        (N'SEF_ADMINISTRATIV', N'FixedAssets.Conservation.Manage'),
        (N'RESP_LOC',          N'FixedAssets.Transfer.ConfirmReceipt'),
        -- M5 (M5 8): ciorna ieșirii, aprobarea, stornarea.
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Disposal.Create'),
        (N'SEF_ADMINISTRATIV', N'FixedAssets.Disposal.Approve'),
        (N'CONTABIL_SEF',      N'FixedAssets.Disposal.Reverse'),
        -- Linia FV-MF a facturii de vanzare (M5 8, pasul M5.3); dreptul e al Vanzarilor, legat doar daca exista.
        (N'CONTABIL_MF',       N'Sales.Invoice.AssetLine'),
        -- Precizare D3: contabilul emite singur factura FV-MF cu dreptul ingust (fara drepturile facturilor Vanzarilor) si cauta clientul.
        (N'CONTABIL_MF',       N'Sales.Invoice.AssetSale'),
        (N'CONTABIL_MF',       N'Core.Partner.View'),
        -- M6 (M6 8): administratorul de patrimoniu tine evidenta de folosinta (casarea doar ciorna, prin dreptul ei); responsabilul de loc vede,
        -- transfera in locatiile lui si confirma primirea. Contabilul de mijloace fixe le are pe toate prin regula modulului.
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.InUse.View'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.InUse.Issue'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.InUse.Transfer'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.InUse.Return'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.InUse.WriteOff'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Handover.Manage'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.ThirdParty.Manage'),
        (N'RESP_LOC',          N'FixedAssets.InUse.View'),
        (N'RESP_LOC',          N'FixedAssets.InUse.Issue'),
        (N'RESP_LOC',          N'FixedAssets.InUse.Transfer'),
        (N'RESP_LOC',          N'FixedAssets.InUse.Return'),
        (N'RESP_LOC',          N'FixedAssets.InUse.ConfirmReceipt'),
        (N'ANGAJAT',           N'FixedAssets.InUse.ConfirmReceipt'),
        -- M7 (M7 8): administratorul de patrimoniu pregateste, porneste, scaneaza si rezolva; seful administrativ valideaza (procesul-verbal);
        -- membrii comisiei (rolul Stocurilor) si responsabilul de loc (la INV-PREDARE) scaneaza; situatiile statutare raman ale contabilului.
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Count.View'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Count.Create'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Count.Start'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Count.Scan'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Count.Resolve'),
        (N'ADMIN_PATRIMONIU',  N'FixedAssets.Reports.View'),
        (N'SEF_ADMINISTRATIV', N'FixedAssets.Count.View'),
        (N'SEF_ADMINISTRATIV', N'FixedAssets.Count.Validate'),
        (N'SEF_ADMINISTRATIV', N'FixedAssets.Reports.View'),
        (N'MEMBRU_COMISIE',    N'FixedAssets.Count.Scan'),
        (N'RESP_LOC',          N'FixedAssets.Count.Scan'),
        -- Plan 5.1 (M1 8): contabilul sef si directorul economic vad tot si aproba reevaluarea si deprecierea (validarea modificarii de valoare);
        -- directorul economic aproba si iesirile, ca seful administrativ (RequireApprovalKinds). Membrul comisiei vede fisele (casarea) si inventarele.
        (N'CONTABIL_SEF',      N'FixedAssets.Forecast.View'),
        (N'CONTABIL_SEF',      N'FixedAssets.InUse.View'),
        (N'CONTABIL_SEF',      N'FixedAssets.Count.View'),
        (N'CONTABIL_SEF',      N'FixedAssets.Reports.View'),
        (N'CONTABIL_SEF',      N'FixedAssets.Reports.Statutory'),
        (N'CONTABIL_SEF',      N'FixedAssets.ValueChange.Validate'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.Depreciation.View'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.Forecast.View'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.InUse.View'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.Count.View'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.Reports.View'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.Reports.Statutory'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.ValueChange.Validate'),
        (N'DIRECTOR_ECONOMIC', N'FixedAssets.Disposal.Approve'),
        (N'MEMBRU_COMISIE',    N'FixedAssets.Asset.View'),
        (N'MEMBRU_COMISIE',    N'FixedAssets.Count.View')
    ) AS v (RoleCode, PermissionCode)
)
INSERT INTO core.RolePermission (RoleId, PermissionId)
SELECT r.Id, p.Id
FROM RoleMap AS m
JOIN core.Role AS r ON r.Code = m.RoleCode AND r.IsSystem = 1
JOIN core.Permission AS p ON p.Code = m.PermissionCode
WHERE NOT EXISTS (SELECT 1 FROM core.RolePermission AS rp WHERE rp.RoleId = r.Id AND rp.PermissionId = p.Id);
