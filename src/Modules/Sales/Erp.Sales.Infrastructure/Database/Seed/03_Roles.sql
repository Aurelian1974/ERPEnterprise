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
    (N'CONTABIL_CLIENTI',   N'Contabil clienți',     N'Consultarea configurării Vânzărilor, expunerea și creditul clienților.'),
    (N'OPERATOR_COMENZI',   N'Operator comenzi',     N'Comenzile tuturor clienților firmei: înregistrarea, confirmarea și închiderea liniilor.'),
    (N'DIRECTOR_COMERCIAL', N'Director comercial',   N'Vânzările firmei, cu aprobarea ofertelor și comenzilor fără limită de valoare.')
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
    SELECT N'DIRECTOR_COMERCIAL', p.Code FROM core.Permission AS p WHERE p.ModuleCode = N'Sales'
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
        (N'CONTABIL_CLIENTI',   N'Sales.Credit.ViewExposure'),
        (N'CONTABIL_CLIENTI',   N'Sales.ETransport.Manage'),
        -- Preturile (V2 8): consultarea listelor pentru toti cei care vand; costul doar key account si contabilitate.
        (N'KEY_ACCOUNT',        N'Sales.PriceList.View'),
        (N'KEY_ACCOUNT',        N'Sales.PriceChange.Prepare'),
        (N'KEY_ACCOUNT',        N'Sales.Price.ViewCost'),
        (N'AGENT_VANZARI',      N'Sales.PriceList.View'),
        (N'AGENT_VANZARI',      N'Sales.Price.Override'),
        (N'TELESALES',          N'Sales.PriceList.View'),
        (N'TELESALES',          N'Sales.Price.Override'),
        (N'OPERATOR_FACTURARE', N'Sales.PriceList.View'),
        (N'OPERATOR_FACTURARE', N'Sales.Price.Override'),
        (N'GESTIONAR',          N'Sales.PriceList.View'),
        (N'GESTIONAR',          N'Sales.PriceChange.Prepare'),
        (N'CONTABIL_CLIENTI',   N'Sales.PriceList.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.Price.ViewCost'),
        -- Discounturile si rabaturile (V2 8): consultarea regulilor pentru cei care vand; acordurile de rabat la key account.
        (N'KEY_ACCOUNT',        N'Sales.Discount.View'),
        (N'KEY_ACCOUNT',        N'Sales.Rebate.Manage'),
        (N'AGENT_VANZARI',      N'Sales.Discount.View'),
        (N'TELESALES',          N'Sales.Discount.View'),
        (N'OPERATOR_COMENZI',   N'Sales.Discount.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.Discount.View'),
        -- Rapoartele si comisioanele (V7 8): agentii pe portofoliu, fara marja; key account cu marja; contabilul cu marja si jurnalul de exceptii.
        (N'AGENT_VANZARI',      N'Sales.Report.View'),
        (N'AGENT_VANZARI',      N'Sales.Commission.View'),
        (N'TELESALES',          N'Sales.Report.View'),
        (N'TELESALES',          N'Sales.Commission.View'),
        (N'KEY_ACCOUNT',        N'Sales.Report.View'),
        (N'KEY_ACCOUNT',        N'Sales.Report.ViewMargin'),
        (N'KEY_ACCOUNT',        N'Sales.Commission.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.Report.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.Report.ViewMargin'),
        (N'CONTABIL_CLIENTI',   N'Sales.ExceptionLog.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.Commission.View'),
        -- Ofertele (V3 8): agentii, key account si telesales pe portofoliu; rezervarea provizorie doar key account si agentii de teren.
        (N'KEY_ACCOUNT',        N'Sales.Quote.View'),
        (N'KEY_ACCOUNT',        N'Sales.Quote.Edit'),
        (N'KEY_ACCOUNT',        N'Sales.Quote.Send'),
        (N'KEY_ACCOUNT',        N'Sales.Quote.Cancel'),
        (N'AGENT_VANZARI',      N'Sales.Quote.View'),
        (N'AGENT_VANZARI',      N'Sales.Quote.Edit'),
        (N'AGENT_VANZARI',      N'Sales.Quote.Send'),
        (N'AGENT_VANZARI',      N'Sales.Quote.Cancel'),
        (N'TELESALES',          N'Sales.Quote.View'),
        (N'TELESALES',          N'Sales.Quote.Edit'),
        (N'TELESALES',          N'Sales.Quote.Send'),
        (N'TELESALES',          N'Sales.Quote.Cancel'),
        (N'KEY_ACCOUNT',        N'Sales.Quote.Reserve'),
        (N'AGENT_VANZARI',      N'Sales.Quote.Reserve'),
        (N'OPERATOR_FACTURARE', N'Sales.Quote.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.Quote.View'),
        -- Comenzile (V3 8): agentii, key account si telesales pe portofoliu, fara data promisa scrisa de mana; operatorul de comenzi pe toata firma.
        (N'KEY_ACCOUNT',        N'Sales.Order.View'),
        (N'KEY_ACCOUNT',        N'Sales.Order.Edit'),
        (N'KEY_ACCOUNT',        N'Sales.Order.Confirm'),
        (N'KEY_ACCOUNT',        N'Sales.Order.Cancel'),
        (N'KEY_ACCOUNT',        N'Sales.Order.CloseLine'),
        (N'AGENT_VANZARI',      N'Sales.Order.View'),
        (N'AGENT_VANZARI',      N'Sales.Order.Edit'),
        (N'AGENT_VANZARI',      N'Sales.Order.Confirm'),
        (N'AGENT_VANZARI',      N'Sales.Order.Cancel'),
        (N'AGENT_VANZARI',      N'Sales.Order.CloseLine'),
        (N'TELESALES',          N'Sales.Order.View'),
        (N'TELESALES',          N'Sales.Order.Edit'),
        (N'TELESALES',          N'Sales.Order.Confirm'),
        (N'TELESALES',          N'Sales.Order.Cancel'),
        (N'TELESALES',          N'Sales.Order.CloseLine'),
        (N'OPERATOR_COMENZI',   N'Sales.Order.View'),
        (N'OPERATOR_COMENZI',   N'Sales.Order.Edit'),
        (N'OPERATOR_COMENZI',   N'Sales.Order.Confirm'),
        (N'OPERATOR_COMENZI',   N'Sales.Order.CloseLine'),
        (N'OPERATOR_COMENZI',   N'Sales.CustomerTerms.View'),
        (N'OPERATOR_COMENZI',   N'Sales.PriceList.View'),
        (N'OPERATOR_FACTURARE', N'Sales.Order.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.Order.View'),
        -- V3.3: importul pentru operatorul de comenzi; proformele pentru facturare si pentru cei care vand (pe portofoliu); incasarile si eliberarea
        -- avansului pentru contabilul de clienti.
        (N'OPERATOR_COMENZI',   N'Sales.Order.Import'),
        (N'OPERATOR_COMENZI',   N'Sales.Proforma.View'),
        (N'OPERATOR_COMENZI',   N'Sales.Proforma.Edit'),
        (N'OPERATOR_FACTURARE', N'Sales.Proforma.View'),
        (N'OPERATOR_FACTURARE', N'Sales.Proforma.Edit'),
        (N'OPERATOR_FACTURARE', N'Sales.Proforma.Issue'),
        (N'OPERATOR_FACTURARE', N'Sales.Proforma.Cancel'),
        (N'OPERATOR_FACTURARE', N'Sales.Proforma.LinkPayment'),
        (N'KEY_ACCOUNT',        N'Sales.Proforma.View'),
        (N'KEY_ACCOUNT',        N'Sales.Proforma.Edit'),
        (N'KEY_ACCOUNT',        N'Sales.Proforma.Issue'),
        (N'AGENT_VANZARI',      N'Sales.Proforma.View'),
        (N'AGENT_VANZARI',      N'Sales.Proforma.Edit'),
        (N'AGENT_VANZARI',      N'Sales.Proforma.Issue'),
        (N'TELESALES',          N'Sales.Proforma.View'),
        (N'TELESALES',          N'Sales.Proforma.Edit'),
        (N'TELESALES',          N'Sales.Proforma.Issue'),
        (N'CONTABIL_CLIENTI',   N'Sales.Proforma.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.Proforma.LinkPayment'),
        (N'CONTABIL_CLIENTI',   N'Sales.Order.ReleaseAdvanceHold'),
        -- Aprobarea pe valoare: cei cu reguli de aprobare (nivelul real vine din sales.SalesApprovalRule).
        (N'KEY_ACCOUNT',        N'Sales.Approval.Value'),
        -- Avizele (V4 8): seful de depozit toate; gestionarul ciorna; agentul de teren livreaza din masina, fara stornare; facturarea si comenzile consulta.
        (N'SEF_DEPOZIT',        N'Sales.DeliveryNote.View'),
        (N'SEF_DEPOZIT',        N'Sales.DeliveryNote.Edit'),
        (N'SEF_DEPOZIT',        N'Sales.DeliveryNote.Validate'),
        (N'SEF_DEPOZIT',        N'Sales.DeliveryNote.Reverse'),
        (N'SEF_DEPOZIT',        N'Sales.DeliveryNote.Confirm'),
        (N'SEF_DEPOZIT',        N'Sales.DeliveryOrder.View'),
        (N'SEF_DEPOZIT',        N'Sales.DeliveryOrder.Edit'),
        (N'SEF_DEPOZIT',        N'Sales.DeliveryOrder.Release'),
        (N'SEF_DEPOZIT',        N'Sales.DeliveryOrder.Pick'),
        (N'SEF_DEPOZIT',        N'Sales.DeliveryPlan.Manage'),
        (N'SEF_DEPOZIT',        N'Sales.ETransport.Manage'),
        (N'SEF_DEPOZIT',        N'Sales.Consignment.Manage'),
        (N'SEF_DEPOZIT',        N'Sales.Order.View'),
        (N'GESTIONAR',          N'Sales.DeliveryNote.View'),
        (N'GESTIONAR',          N'Sales.DeliveryNote.Edit'),
        (N'GESTIONAR',          N'Sales.DeliveryOrder.View'),
        (N'GESTIONAR',          N'Sales.DeliveryOrder.Pick'),
        (N'AGENT_VANZARI',      N'Sales.DeliveryNote.View'),
        (N'AGENT_VANZARI',      N'Sales.DeliveryNote.Edit'),
        (N'AGENT_VANZARI',      N'Sales.DeliveryNote.Validate'),
        (N'OPERATOR_FACTURARE', N'Sales.DeliveryNote.View'),
        (N'OPERATOR_FACTURARE', N'Sales.DeliveryNote.Confirm'),
        (N'OPERATOR_COMENZI',   N'Sales.DeliveryNote.View'),
        -- Facturile (V5 8): operatorul de facturare toate; agentul de teren factura cu livrare din masina; contabilul de clienti consulta si corecteaza
        -- datele e-Factura; comenzile si depozitul consulta.
        (N'OPERATOR_FACTURARE', N'Sales.Invoice.View'),
        (N'OPERATOR_FACTURARE', N'Sales.Invoice.Edit'),
        (N'OPERATOR_FACTURARE', N'Sales.Invoice.Validate'),
        (N'OPERATOR_FACTURARE', N'Sales.Invoice.Mass'),
        (N'OPERATOR_FACTURARE', N'Sales.Invoice.Advance'),
        (N'OPERATOR_FACTURARE', N'Sales.Invoice.WithDelivery'),
        (N'OPERATOR_FACTURARE', N'Sales.Invoice.AssetLine'),
        (N'OPERATOR_FACTURARE', N'Sales.BillingPlan.Manage'),
        (N'OPERATOR_FACTURARE', N'Sales.EInvoice.View'),
        (N'OPERATOR_FACTURARE', N'Sales.EInvoice.Resubmit'),
        (N'OPERATOR_FACTURARE', N'Sales.EInvoice.Correct'),
        (N'AGENT_VANZARI',      N'Sales.Invoice.View'),
        (N'AGENT_VANZARI',      N'Sales.Invoice.Edit'),
        (N'AGENT_VANZARI',      N'Sales.Invoice.Validate'),
        (N'AGENT_VANZARI',      N'Sales.Invoice.WithDelivery'),
        (N'CONTABIL_CLIENTI',   N'Sales.Invoice.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.Invoice.ViewCost'),
        (N'CONTABIL_CLIENTI',   N'Sales.EInvoice.View'),
        (N'CONTABIL_CLIENTI',   N'Sales.EInvoice.Correct'),
        (N'OPERATOR_COMENZI',   N'Sales.Invoice.View'),
        (N'SEF_DEPOZIT',        N'Sales.Invoice.View'),
        -- Retururile si notele de credit (V6 8).
        (N'AGENT_VANZARI',      N'Sales.Return.View'),
        (N'AGENT_VANZARI',      N'Sales.Return.Edit'),
        (N'KEY_ACCOUNT',        N'Sales.Return.View'),
        (N'KEY_ACCOUNT',        N'Sales.Return.Edit'),
        (N'OPERATOR_COMENZI',   N'Sales.Return.View'),
        (N'OPERATOR_COMENZI',   N'Sales.Return.Edit'),
        (N'SEF_DEPOZIT',        N'Sales.Return.View'),
        (N'SEF_DEPOZIT',        N'Sales.Return.Receive'),
        (N'SEF_DEPOZIT',        N'Sales.Return.Disposition'),
        (N'GESTIONAR',          N'Sales.Return.View'),
        (N'GESTIONAR',          N'Sales.Return.Receive'),
        (N'OPERATOR_FACTURARE', N'Sales.Return.View'),
        (N'OPERATOR_FACTURARE', N'Sales.Credit.Edit'),
        (N'OPERATOR_FACTURARE', N'Sales.Credit.Validate'),
        (N'CONTABIL_CLIENTI',   N'Sales.Return.View'),
        -- Soldurile clientilor din portofoliu (F3 8; Finantele restrang lista la portofoliu, IPartnerVisibility).
        (N'AGENT_VANZARI',      N'Fin.PartnerBalance.View'),
        -- Integrarile ANAF (02.14, 8): mesajele SPV ale facturilor si validarea XML-ului.
        (N'OPERATOR_FACTURARE', N'Intg.Message.View'),
        (N'OPERATOR_FACTURARE', N'Intg.Validator.Use')
    ) AS fixed (RoleCode, PermissionCode)
)
INSERT INTO core.RolePermission (RoleId, PermissionId)
SELECT r.Id, p.Id
FROM RoleMap AS m
JOIN core.Role AS r ON r.Code = m.RoleCode AND r.IsSystem = 1
JOIN core.Permission AS p ON p.Code = m.PermissionCode
WHERE NOT EXISTS (SELECT 1 FROM core.RolePermission AS rp WHERE rp.RoleId = r.Id AND rp.PermissionId = p.Id);
