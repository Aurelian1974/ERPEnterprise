-- Rolurile de sistem ale Stocurilor si permisiunile lor (02.05, S1 8). Rolurile se creeaza daca lipsesc; legaturile se adauga doar daca
-- lipsesc (MIG-06). ADMIN si CONTABIL_SEF primesc toate permisiunile Inv, AUDITOR consultarea.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.Role AS target
USING (VALUES
    (N'SEF_DEPOZIT',      N'Șef depozit',      N'Gestiunile, blocarea lor, gestionarii și predarea, setările de stoc ale articolelor.'),
    (N'GESTIONAR',        N'Gestionar',        N'Consultarea gestiunilor, de obicei limitată la gestiunea proprie.'),
    (N'CONTABIL_STOCURI', N'Contabil stocuri', N'Toate permisiunile Stocurilor, fără schimbarea metodei de evaluare.'),
    (N'RESP_CALITATE',    N'Responsabil calitate', N'Loturile: carantina și eliberarea, blocarea, atributele, retragerile.'),
    (N'SEF_VANZARI',      N'Șef vânzări',      N'Disponibilul și rezervările: prelungirea, prioritatea, preluarea de la altă comandă.'),
    (N'AGENT_VANZARI',    N'Agent vânzări',    N'Disponibilul și rezervările, prelungirea rezervărilor.'),
    (N'NUMARATOR',        N'Numărător',        N'Introducerea numărărilor de inventar pe listele echipei.'),
    (N'MEMBRU_COMISIE',   N'Membru comisie inventar', N'Inventarele, numărarea și stabilirea cauzelor diferențelor.'),
    (N'DIRECTOR_ECONOMIC', N'Director economic', N'Inventarele cu scripticul și aprobarea inventarelor peste prag.')
) AS source (Code, Name, Description)
ON target.Code = source.Code
WHEN MATCHED AND target.IsSystem = 1 AND (target.Name <> source.Name OR ISNULL(target.Description, N'') <> source.Description) THEN
    UPDATE SET Name = source.Name, Description = source.Description, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, Description, IsSystem, CreatedBy)
    VALUES (source.Code, source.Name, source.Description, 1, 1);

WITH RoleMap (RoleCode, PermissionCode) AS (
    SELECT N'ADMIN', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Inv'
    UNION ALL
    SELECT N'CONTABIL_SEF', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Inv'
    UNION ALL
    SELECT N'CONTABIL_STOCURI', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Inv'
        AND p.Code NOT IN (N'Inv.ValuationMethod.Change', N'Inv.LoadUnload.Approve', N'Inv.Count.Approve', N'Inv.Reconciliation.Override',
            N'Inv.Depreciation.Approve')
    UNION ALL
    SELECT RoleCode, PermissionCode FROM (VALUES
        (N'SEF_DEPOZIT', N'Inv.Warehouse.View'),
        (N'SEF_DEPOZIT', N'Inv.Warehouse.Block'),
        (N'SEF_DEPOZIT', N'Inv.Warehouse.Keeper'),
        (N'SEF_DEPOZIT', N'Inv.ItemSettings.Manage'),
        (N'SEF_DEPOZIT', N'Inv.Document.View'),
        (N'SEF_DEPOZIT', N'Inv.Transfer.Edit'),
        (N'SEF_DEPOZIT', N'Inv.Transfer.Validate'),
        (N'SEF_DEPOZIT', N'Inv.Consumption.Edit'),
        (N'SEF_DEPOZIT', N'Inv.Consumption.Validate'),
        (N'SEF_DEPOZIT', N'Inv.LoadUnload.Edit'),
        (N'SEF_DEPOZIT', N'Inv.LoadUnload.Validate'),
        (N'SEF_DEPOZIT', N'Inv.Custody.Edit'),
        (N'SEF_DEPOZIT', N'Inv.Custody.Validate'),
        (N'SEF_DEPOZIT', N'Inv.Document.Reverse'),
        (N'GESTIONAR',   N'Inv.Warehouse.View'),
        (N'GESTIONAR',   N'Inv.Document.View'),
        (N'GESTIONAR',   N'Inv.Transfer.Edit'),
        (N'GESTIONAR',   N'Inv.Transfer.Validate'),
        (N'GESTIONAR',   N'Inv.Consumption.Edit'),
        (N'GESTIONAR',   N'Inv.Consumption.Validate'),
        (N'GESTIONAR',   N'Inv.LoadUnload.Edit'),
        (N'DIRECTOR_GENERAL', N'Inv.LoadUnload.Approve'),
        (N'DIRECTOR_GENERAL', N'Inv.Document.View'),
        (N'AUDITOR',     N'Inv.Document.View'),
        (N'AUDITOR',     N'Inv.Warehouse.View'),
        (N'RESP_CALITATE', N'Inv.Lot.View'),
        (N'RESP_CALITATE', N'Inv.Lot.Edit'),
        (N'RESP_CALITATE', N'Inv.Lot.Release'),
        (N'RESP_CALITATE', N'Inv.Lot.Block'),
        (N'RESP_CALITATE', N'Inv.Warehouse.View'),
        (N'SEF_DEPOZIT', N'Inv.Lot.View'),
        (N'SEF_DEPOZIT', N'Inv.Lot.Block'),
        (N'SEF_DEPOZIT', N'Inv.Lot.OverrideShelfLife'),
        (N'GESTIONAR',   N'Inv.Lot.View'),
        (N'GESTIONAR',   N'Inv.LotChange.Edit'),
        (N'SEF_DEPOZIT', N'Inv.LotChange.Edit'),
        (N'RESP_CALITATE', N'Inv.Recall.Edit'),
        (N'RESP_CALITATE', N'Inv.Recall.Validate'),
        (N'RESP_CALITATE', N'Inv.Recall.Close'),
        (N'AGENT_VANZARI', N'Inv.Availability.View'),
        (N'AGENT_VANZARI', N'Inv.Reservation.View'),
        (N'AGENT_VANZARI', N'Inv.Reservation.Extend'),
        (N'AGENT_VANZARI', N'Inv.Lot.View'),
        (N'SEF_VANZARI',   N'Inv.Availability.View'),
        (N'SEF_VANZARI',   N'Inv.Reservation.View'),
        (N'SEF_VANZARI',   N'Inv.Reservation.Manual'),
        (N'SEF_VANZARI',   N'Inv.Reservation.Extend'),
        (N'SEF_VANZARI',   N'Inv.Reservation.Priority'),
        (N'SEF_VANZARI',   N'Inv.Reservation.Override'),
        (N'SEF_VANZARI',   N'Inv.Reservation.AllocateManual'),
        (N'SEF_DEPOZIT',   N'Inv.Availability.View'),
        (N'SEF_DEPOZIT',   N'Inv.Reservation.View'),
        (N'SEF_DEPOZIT',   N'Inv.Reservation.Manual'),
        (N'SEF_DEPOZIT',   N'Inv.Reservation.AllocateManual'),
        (N'GESTIONAR',     N'Inv.Availability.View'),
        (N'GESTIONAR',     N'Inv.Reservation.View'),
        (N'GESTIONAR',     N'Inv.Count.View'),
        (N'NUMARATOR',     N'Inv.Count.Enter'),
        (N'MEMBRU_COMISIE', N'Inv.Count.View'),
        (N'MEMBRU_COMISIE', N'Inv.Count.Enter'),
        (N'MEMBRU_COMISIE', N'Inv.Count.Settle'),
        (N'DIRECTOR_ECONOMIC', N'Inv.Count.View'),
        (N'DIRECTOR_ECONOMIC', N'Inv.Count.ViewBook'),
        (N'DIRECTOR_ECONOMIC', N'Inv.Count.Approve'),
        (N'DIRECTOR_ECONOMIC', N'Inv.Report.View'),
        (N'DIRECTOR_ECONOMIC', N'Inv.Report.ViewValue'),
        (N'DIRECTOR_ECONOMIC', N'Inv.Depreciation.Approve'),
        (N'SEF_DEPOZIT',   N'Inv.Report.View'),
        (N'GESTIONAR',     N'Inv.Report.View')
    ) AS fixed (RoleCode, PermissionCode)
)
INSERT INTO core.RolePermission (RoleId, PermissionId)
SELECT r.Id, p.Id
FROM RoleMap AS m
JOIN core.Role AS r ON r.Code = m.RoleCode AND r.IsSystem = 1
JOIN core.Permission AS p ON p.Code = m.PermissionCode
WHERE NOT EXISTS (SELECT 1 FROM core.RolePermission AS rp WHERE rp.RoleId = r.Id AND rp.PermissionId = p.Id);
