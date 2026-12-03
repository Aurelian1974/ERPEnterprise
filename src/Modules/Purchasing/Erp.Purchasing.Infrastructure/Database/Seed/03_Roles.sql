-- Rolurile de sistem ale Achizitiilor si permisiunile lor (02.04, A1 8). Rolurile se creeaza daca lipsesc; legaturile se adauga doar daca lipsesc
-- (MIG-06). Rolurile altor module (GESTIONAR, SEF_DEPOZIT, MEMBRU_COMISIE, RESP_CALITATE ale Stocurilor; DIRECTOR_FINANCIAR, DIRECTOR_GENERAL ale
-- Finantelor) sunt definite de modulele lor, al caror seed ruleaza inaintea acestuia (ModuleOrder); aici primesc doar drepturile din Achizitii.
-- ADMIN primeste toate permisiunile Purch, AUDITOR consultarea.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.Role AS target
USING (VALUES
    (N'SEF_ACHIZITII',     N'Șef achiziții',       N'Toate permisiunile Achizițiilor din configurare, plus aprobările din A2 și A3.'),
    (N'ACHIZITOR',         N'Achizitor',           N'Condițiile furnizorilor, catalogul și prețurile lor; consultare pe restul configurării.'),
    (N'CONTABIL_FURNIZORI', N'Contabil furnizori', N'Consultarea configurării Achizițiilor și potrivirea facturilor prin catalogul furnizorului.'),
    (N'ACHIZITOR_IMPORT',  N'Achizitor import',    N'Dosarele de import, consultarea DVI-urilor și repartizarea costurilor de achiziție.'),
    (N'SOLICITANT',        N'Solicitant',          N'Referatele de necesitate proprii.')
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
        (N'CONTABIL_FURNIZORI', N'Purch.Receipt.EditPrice'),
        -- Facturile (A5 8): contabilul de furnizori are tot, fara validarea fara SPV si inaintea aprobarii; achizitorul vede si decide diferentele; contabilul sef are tot.
        (N'CONTABIL_FURNIZORI', N'Purch.Inbox.View'),
        (N'CONTABIL_FURNIZORI', N'Purch.Inbox.Process'),
        (N'CONTABIL_FURNIZORI', N'Purch.Invoice.View'),
        (N'CONTABIL_FURNIZORI', N'Purch.Invoice.Edit'),
        (N'CONTABIL_FURNIZORI', N'Purch.Invoice.Validate'),
        (N'CONTABIL_FURNIZORI', N'Purch.Invoice.Reverse'),
        (N'CONTABIL_FURNIZORI', N'Purch.Invoice.DecideDifferences'),
        (N'CONTABIL_FURNIZORI', N'Purch.Invoice.EditVat'),
        (N'CONTABIL_FURNIZORI', N'Purch.CostSplitTemplate.Manage'),
        (N'ACHIZITOR',          N'Purch.Inbox.View'),
        (N'ACHIZITOR',          N'Purch.Invoice.View'),
        (N'ACHIZITOR',          N'Purch.Invoice.DecideDifferences'),
        (N'CONTABIL_SEF',       N'Purch.Inbox.View'),
        (N'CONTABIL_SEF',       N'Purch.Inbox.Process'),
        (N'CONTABIL_SEF',       N'Purch.Invoice.View'),
        (N'CONTABIL_SEF',       N'Purch.Invoice.Edit'),
        (N'CONTABIL_SEF',       N'Purch.Invoice.Validate'),
        (N'CONTABIL_SEF',       N'Purch.Invoice.Reverse'),
        (N'CONTABIL_SEF',       N'Purch.Invoice.DecideDifferences'),
        (N'CONTABIL_SEF',       N'Purch.Invoice.EditVat'),
        (N'CONTABIL_SEF',       N'Purch.Invoice.ValidateWithoutSpv'),
        (N'CONTABIL_SEF',       N'Purch.Invoice.ValidateBeforeApproval'),
        (N'CONTABIL_SEF',       N'Purch.CostSplitTemplate.Manage'),
        -- Importul (A6 8): contabilul de furnizori face DVI-ul și repartizarea; contabilul de stocuri validează repartizarea; achizitorul de import urmărește dosarele.
        (N'CONTABIL_FURNIZORI', N'Purch.Customs.View'),
        (N'CONTABIL_FURNIZORI', N'Purch.Customs.Edit'),
        (N'CONTABIL_FURNIZORI', N'Purch.Customs.Validate'),
        (N'CONTABIL_FURNIZORI', N'Purch.Customs.Reverse'),
        (N'CONTABIL_FURNIZORI', N'Purch.CustomsTariff.Manage'),
        (N'CONTABIL_FURNIZORI', N'Purch.LandedCost.Edit'),
        (N'CONTABIL_STOCURI',   N'Purch.LandedCost.Validate'),
        (N'CONTABIL_STOCURI',   N'Purch.Customs.View'),
        (N'ACHIZITOR_IMPORT',   N'Purch.ImportShipment.Manage'),
        (N'ACHIZITOR_IMPORT',   N'Purch.Customs.View'),
        (N'ACHIZITOR_IMPORT',   N'Purch.LandedCost.Edit'),
        (N'ACHIZITOR_IMPORT',   N'Purch.Order.View'),
        (N'ACHIZITOR_IMPORT',   N'Purch.Invoice.View'),
        (N'ACHIZITOR_IMPORT',   N'Purch.Receipt.View'),
        -- Necesarul și ofertele (A2 8): solicitantul și gestionarul fac referate; achizitorul are necesarul, cererile de ofertă și atribuirea.
        (N'SOLICITANT',         N'Purch.Request.Create'),
        (N'GESTIONAR',          N'Purch.Request.Create'),
        (N'ACHIZITOR',          N'Purch.Request.Create'),
        (N'ACHIZITOR',          N'Purch.Need.Manage'),
        (N'ACHIZITOR',          N'Purch.Rfq.Manage'),
        (N'ACHIZITOR',          N'Purch.Quotation.Award'),
        -- Rapoarte și trasabilitate (A7 8); Auditorul primește automat consultările (.View) și, explicit, valorile din rapoarte.
        (N'ACHIZITOR',          N'Purch.Report.View'),
        (N'ACHIZITOR',          N'Purch.Report.ViewValue'),
        (N'ACHIZITOR',          N'Purch.Performance.View'),
        (N'ACHIZITOR',          N'Purch.SupplierEvaluation.Edit'),
        (N'ACHIZITOR',          N'Purch.Dashboard.View'),
        (N'ACHIZITOR',          N'Purch.LeadTime.Accept'),
        (N'CONTABIL_FURNIZORI', N'Purch.Report.View'),
        (N'CONTABIL_FURNIZORI', N'Purch.Report.ViewValue'),
        (N'CONTABIL_FURNIZORI', N'Purch.ExceptionLog.View'),
        (N'AUDITOR',            N'Purch.Report.ViewValue'),
        (N'RESP_CALITATE',      N'Purch.Performance.View'),
        (N'RESP_CALITATE',      N'Purch.SupplierEvaluation.Edit')
    ) AS fixed (RoleCode, PermissionCode)
)
INSERT INTO core.RolePermission (RoleId, PermissionId)
SELECT r.Id, p.Id
FROM RoleMap AS m
JOIN core.Role AS r ON r.Code = m.RoleCode AND r.IsSystem = 1
JOIN core.Permission AS p ON p.Code = m.PermissionCode
WHERE NOT EXISTS (SELECT 1 FROM core.RolePermission AS rp WHERE rp.RoleId = r.Id AND rp.PermissionId = p.Id);
