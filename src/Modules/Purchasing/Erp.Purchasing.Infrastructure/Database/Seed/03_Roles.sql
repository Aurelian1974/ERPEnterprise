-- Rolurile de sistem ale Achizitiilor si permisiunile lor (02.04, A1 8). Rolurile se creeaza daca lipsesc; legaturile se adauga doar daca lipsesc
-- (MIG-06). GESTIONAR e definit de Stocuri (seed-ul inv ruleaza dupa acesta); aici se repeta definitia lui identica, ca sa primeasca dreptul
-- din Achizitii si la prima instalare. ADMIN primeste toate permisiunile Purch, AUDITOR consultarea.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.Role AS target
USING (VALUES
    (N'SEF_ACHIZITII',     N'Șef achiziții',       N'Toate permisiunile Achizițiilor din configurare, plus aprobările din A2 și A3.'),
    (N'ACHIZITOR',         N'Achizitor',           N'Condițiile furnizorilor, catalogul și prețurile lor; consultare pe restul configurării.'),
    (N'CONTABIL_FURNIZORI', N'Contabil furnizori', N'Consultarea configurării Achizițiilor și potrivirea facturilor prin catalogul furnizorului.'),
    (N'GESTIONAR',         N'Gestionar',           N'Consultarea gestiunilor, de obicei limitată la gestiunea proprie.'),
    -- Rolurile Stocurilor folosite la recepție (A4 8), cu definiția lor identică, ca să existe și la prima instalare (seed-ul inv ruleaza dupa acesta).
    (N'SEF_DEPOZIT',       N'Șef depozit',         N'Gestiunile, blocarea lor, gestionarii și predarea, setările de stoc ale articolelor.'),
    (N'MEMBRU_COMISIE',    N'Membru comisie inventar', N'Inventarele, numărarea și stabilirea cauzelor diferențelor.'),
    (N'RESP_CALITATE',     N'Responsabil calitate', N'Loturile: carantina și eliberarea, blocarea, atributele, retragerile.')
) AS source (Code, Name, Description)
ON target.Code = source.Code
WHEN MATCHED AND target.IsSystem = 1 AND (target.Name <> source.Name OR ISNULL(target.Description, N'') <> source.Description) THEN
    UPDATE SET Name = source.Name, Description = source.Description, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, Description, IsSystem, CreatedBy)
    VALUES (source.Code, source.Name, source.Description, 1, 1);

WITH RoleMap (RoleCode, PermissionCode) AS (
    SELECT N'ADMIN', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Purch'
    UNION ALL
    SELECT N'SEF_ACHIZITII', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Purch'
    UNION ALL
    SELECT N'AUDITOR', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Purch' AND p.Code LIKE N'%.View'
    UNION ALL
    SELECT RoleCode, PermissionCode FROM (VALUES
        (N'ACHIZITOR',          N'Purch.SupplierTerms.View'),
        (N'ACHIZITOR',          N'Purch.SupplierTerms.Manage'),
        (N'ACHIZITOR',          N'Purch.SupplierItem.Manage'),
        (N'ACHIZITOR',          N'Purch.PriceList.View'),
        (N'ACHIZITOR',          N'Purch.PriceList.Manage'),
        (N'ACHIZITOR',          N'Purch.Order.View'),
        (N'ACHIZITOR',          N'Purch.Order.Manage'),
        (N'ACHIZITOR',          N'Purch.Order.Send'),
        (N'DIRECTOR_FINANCIAR', N'Purch.Order.View'),
        (N'DIRECTOR_GENERAL',   N'Purch.Order.View'),
        (N'CONTABIL_FURNIZORI', N'Purch.Order.View'),
        (N'GESTIONAR',          N'Purch.Order.View'),
        (N'CONTABIL_FURNIZORI', N'Purch.SupplierTerms.View'),
        (N'CONTABIL_FURNIZORI', N'Purch.PriceList.View'),
        (N'CONTABIL_FURNIZORI', N'Purch.SupplierItem.Manage'),
        (N'GESTIONAR',          N'Purch.PriceList.View'),
        -- Recepția (A4 8): Gestionar, Șef depozit, Membru comisie, Responsabil calitate, Achizitor, Contabil furnizori.
        (N'GESTIONAR',          N'Purch.DeliveryNote.Manage'),
        (N'GESTIONAR',          N'Purch.Receipt.View'),
        (N'GESTIONAR',          N'Purch.Receipt.Edit'),
        (N'GESTIONAR',          N'Purch.Receipt.Validate'),
        (N'GESTIONAR',          N'Purch.Return.Edit'),
        (N'SEF_DEPOZIT',        N'Purch.DeliveryNote.Manage'),
        (N'SEF_DEPOZIT',        N'Purch.Receipt.View'),
        (N'SEF_DEPOZIT',        N'Purch.Receipt.Edit'),
        (N'SEF_DEPOZIT',        N'Purch.Receipt.Validate'),
        (N'SEF_DEPOZIT',        N'Purch.Receipt.Reverse'),
        (N'SEF_DEPOZIT',        N'Purch.Receipt.AcceptOverTolerance'),
        (N'SEF_DEPOZIT',        N'Purch.ReceiptCommittee.Manage'),
        (N'SEF_DEPOZIT',        N'Purch.Return.Edit'),
        (N'SEF_DEPOZIT',        N'Purch.Return.Validate'),
        (N'MEMBRU_COMISIE',     N'Purch.Receipt.View'),
        (N'RESP_CALITATE', N'Purch.Receipt.View'),
        (N'RESP_CALITATE', N'Purch.Receipt.AcceptShortShelfLife'),
        (N'RESP_CALITATE', N'Purch.Return.Edit'),
        (N'ACHIZITOR',          N'Purch.Receipt.View'),
        (N'ACHIZITOR',          N'Purch.Return.Edit'),
        (N'ACHIZITOR',          N'Purch.Return.Manual'),
        (N'CONTABIL_FURNIZORI', N'Purch.Receipt.View'),
        (N'CONTABIL_FURNIZORI', N'Purch.Receipt.EditPrice')
    ) AS fixed (RoleCode, PermissionCode)
)
INSERT INTO core.RolePermission (RoleId, PermissionId)
SELECT r.Id, p.Id
FROM RoleMap AS m
JOIN core.Role AS r ON r.Code = m.RoleCode AND r.IsSystem = 1
JOIN core.Permission AS p ON p.Code = m.PermissionCode
WHERE NOT EXISTS (SELECT 1 FROM core.RolePermission AS rp WHERE rp.RoleId = r.Id AND rp.PermissionId = p.Id);
