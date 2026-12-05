-- Modelele de contare ale livrarii (02.03 Vanzari, V4 3.3 pasul 8, 3.8; 02.02, C2 3.2, 3.3; MIG-06). Miscarea de stoc a avizului isi trimite singura descarcarea
-- de gestiune, „607 = 371” (MiscareStocValidata, ISSUE_SALE si RETURN_FROM_CUSTOMER, 16_InventoryPostingModels); avizul trimite valoarea de facturat, „418 = 707”
-- (componenta Net, venitul pe centrul de cost si gestiune) si TVA-ul neexigibil, „418 = 4428” (componenta Vat). Stornarea avizului nefacturat (AvizStornat) are
-- conturile inverse. Cheia noua CustomerInvoicesToIssue: override → rolul CustomerInvoicesToIssue (418) → implicit. Un model se creeaza doar daca tipul lui de
-- eveniment nu are inca model (clientul il poate schimba din ecran). CopyDimensions: 60 ca la venitul facturii (11_PostingModels).
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE fin.AccountKey AS target
USING (VALUES
    ('CustomerInvoicesToIssue', N'Clienți - facturi de întocmit (418)', N'Override → rolul CustomerInvoicesToIssue → implicit')
) AS source (Code, Name, Chain)
ON target.Code = source.Code
WHEN MATCHED AND (target.Name <> source.Name OR target.Chain <> source.Chain) THEN UPDATE SET Name = source.Name, Chain = source.Chain
WHEN NOT MATCHED BY TARGET THEN INSERT (Code, Name, Chain) VALUES (source.Code, source.Name, source.Chain);

DECLARE @Chart int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

INSERT INTO fin.GlAccountRoleAssignment (CompanyId, Role, AccountId, ValidFrom, CreatedBy)
SELECT NULL, 'CustomerInvoicesToIssue', a.Id, '20000101', 1
FROM fin.GlAccount AS a
WHERE a.ChartId = @Chart AND a.Code = N'418'
  AND NOT EXISTS (SELECT 1 FROM fin.GlAccountRoleAssignment AS r WHERE r.CompanyId IS NULL AND r.Role = 'CustomerInvoicesToIssue' AND r.PartnerKind IS NULL
                  AND r.CurrencyCode IS NULL);

DECLARE @New TABLE (EventType varchar(80));
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
OUTPUT inserted.EventType INTO @New
SELECT t.EventType, t.Name, j.Id, 1, 1
FROM (VALUES ('LivrareEfectuata', N'Livrare pe aviz (de facturat)'), ('AvizStornat', N'Stornarea avizului nefacturat')) AS t (EventType, Name)
CROSS JOIN fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'ST' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = t.EventType);

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM @New AS n
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType;

DECLARE @Lines TABLE (EventType varchar(80), LineNumber int, Component varchar(40), Side tinyint, AccountKey varchar(40), DefaultCode nvarchar(20),
                      CopyDimensions tinyint);
INSERT INTO @Lines VALUES
    ('LivrareEfectuata', 1, 'Net', 1, 'CustomerInvoicesToIssue', N'418',  0),
    ('LivrareEfectuata', 2, 'Net', 2, 'Revenue',                 N'707',  60),
    ('LivrareEfectuata', 3, 'Vat', 1, 'CustomerInvoicesToIssue', N'418',  0),
    ('LivrareEfectuata', 4, 'Vat', 2, 'VatPending',              N'4428', 0),
    ('AvizStornat',      1, 'Net', 1, 'Revenue',                 N'707',  60),
    ('AvizStornat',      2, 'Net', 2, 'CustomerInvoicesToIssue', N'418',  0),
    ('AvizStornat',      3, 'Vat', 1, 'VatPending',              N'4428', 0),
    ('AvizStornat',      4, 'Vat', 2, 'CustomerInvoicesToIssue', N'418',  0);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, l.LineNumber, l.Component, NULL, l.Side, l.AccountKey, a.Id, l.CopyDimensions, N'{DocumentNumber}'
FROM @Lines AS l
JOIN @New AS n ON n.EventType = l.EventType
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = l.DefaultCode;

-- Avansul (V5 3.3, 3.9): „Advance” = baza facturii de avans, 4111 = 419, si cu minus a regularizarii pe factura finala (419 = 4111).
-- Factura din avize (V5 3.9): liniile din aviz inchid 418 cu valoarea avizului (DeliveredNet) si muta TVA-ul avizului din 4428 (DeliveredVat: 4428 = 418), in
-- ambele variante ale modelului FacturaEmisa (cu TVA la incasare TVA-ul facturii ramane pe 4428 prin componenta Vat). Liniile se adauga doar variantelor
-- care nu au inca o linie pentru componenta (clientul poate schimba modelul din ecran).
DECLARE @InvoiceLines TABLE (LineNumber int, Component varchar(40), Side tinyint, AccountKey varchar(40), DefaultCode nvarchar(20));
INSERT INTO @InvoiceLines VALUES
    (11, 'DeliveredNet', 2, 'CustomerInvoicesToIssue', N'418'),
    (12, 'DeliveredVat', 1, 'VatPending',              N'4428'),
    (13, 'DeliveredVat', 2, 'CustomerInvoicesToIssue', N'418'),
    (14, 'Advance',      2, 'CustomerAdvance',         N'419');

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, l.LineNumber, l.Component, NULL, l.Side, l.AccountKey, a.Id, CASE WHEN l.Component = 'Advance' THEN 1 ELSE 0 END, N'{DocumentNumber}'
FROM fin.PostingModel AS pm
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id
CROSS JOIN @InvoiceLines AS l
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = l.DefaultCode
WHERE pm.EventType = 'FacturaEmisa' AND pv.Priority IN (10, 90)
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS x WHERE x.VariantId = pv.Id AND x.Component = l.Component)
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS x WHERE x.VariantId = pv.Id AND x.LineNumber = l.LineNumber);

-- Nota de credit de pret (Vanzari V6 3.5, 3.9): „Discount” = diferenta de pret, rabatul si bonusul acordate dupa facturare, cu minus pe 709 („709 = 4111”
-- in rosu, ca restul notei). Cheia SalesDiscount (709) e noua. Linia se adauga variantelor FacturaEmisa doar daca lipseste.
MERGE fin.AccountKey AS target
USING (VALUES ('SalesDiscount', N'Reduceri comerciale acordate (709)', N'Override → implicit')) AS source (Code, Name, Chain)
ON target.Code = source.Code
WHEN MATCHED AND (target.Name <> source.Name OR target.Chain <> source.Chain) THEN UPDATE SET Name = source.Name, Chain = source.Chain
WHEN NOT MATCHED BY TARGET THEN INSERT (Code, Name, Chain) VALUES (source.Code, source.Name, source.Chain);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) + 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id), 'Discount', NULL, 2, 'SalesDiscount', a.Id, 60,
       N'{DocumentNumber}'
FROM fin.PostingModel AS pm
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = N'709'
WHERE pm.EventType = 'FacturaEmisa' AND pv.Priority IN (10, 90)
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS x WHERE x.VariantId = pv.Id AND x.Component = 'Discount');
