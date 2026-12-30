-- Modelul de contare al recepției de la furnizor (02.04 Achiziții, A4 4.7; 02.02, C2 3.2, 3.3; MIG-06). Mișcarea de stoc a NIR-ului își trimite singură „371 = 408”
-- (MiscareStocValidata, 16_InventoryPostingModels, contrapartida 408 pentru RECEIPT_PURCHASE); NIR-ul trimite doar TVA-ul de cumpărare al cantității nefacturate,
-- „4428 = 408” (componenta Vat), și, fără modulul Stocuri licențiat, valoarea mărfii, „371 = 408” (componenta StockDirect). Liniile 4428 și 408 nu poartă gestiunea
-- (CopyDimensions = 0), ca să nu intre în concordanța stocului pe gestiune (371 − 378 − 4428); concordanța lui 408 e a Achizițiilor (IReceivedNotInvoiced, zona 5).
-- NIR-ul de stornare (A4 4.10, ReceptieNIRStornata) trimite aceleași componente cu semn opus și are același model. TvaReceptieNefacturata (R218) duce numai
-- TVA-ul, „4428 = 408”, când marfa facturată înaintea recepției redevine nefacturată (stornarea internă a facturii), și cu minus la stornarea NIR-ului ei. Un model se creează doar dacă tipul lui de eveniment nu are încă model (clientul îl poate schimba din ecran). Cheile 371, 408 și 4428 sunt deja definite (Stock,
-- GoodsReceivedNotInvoiced, VatPending). CopyDimensions: 16 gestiune.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Chart int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

DECLARE @New TABLE (EventType varchar(80));

INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
OUTPUT inserted.EventType INTO @New
SELECT t.EventType, t.Name, j.Id, 1, 1
FROM (VALUES ('ReceptieNIRValidata', N'Recepție de la furnizor (NIR)'), ('ReceptieNIRStornata', N'Stornare recepție (NIR de stornare)'),
             ('TvaReceptieNefacturata', N'TVA neexigibil al recepției redevenite nefacturate')) AS t (EventType, Name)
CROSS JOIN fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'ST' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = t.EventType);

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM @New AS n
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType;

DECLARE @Lines TABLE (LineNumber int, Component varchar(40), Side tinyint, AccountKey varchar(40), DefaultCode nvarchar(20), CopyDimensions tinyint);
INSERT INTO @Lines VALUES
    (1, 'Vat',         1, 'VatPending',               N'4428', 0),
    (2, 'Vat',         2, 'GoodsReceivedNotInvoiced', N'408',  0),
    (3, 'StockDirect', 1, 'Stock',                    N'371',  16),
    (4, 'StockDirect', 2, 'GoodsReceivedNotInvoiced', N'408',  0);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, l.LineNumber, l.Component, NULL, l.Side, l.AccountKey, a.Id, l.CopyDimensions, N'{DocumentNumber}'
FROM @Lines AS l
JOIN @New AS n ON l.Component = 'Vat' OR n.EventType <> 'TvaReceptieNefacturata'
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = l.DefaultCode;

-- Returul la furnizor (A4 4.7, 4.11; ReturFurnizorValidat): iesirea din stoc o conteaza miscarea RETURN_TO_SUPPLIER („408 = 371”, 16_InventoryPostingModels); returul
-- trimite TVA-ul liniilor NIR inca nefacturate, „408 = 4428” (componenta Vat, inversul notei de la receptie), si, fara modulul Stocuri, marfa, „408 = 371” (StockDirect).
DECLARE @ReturnModel TABLE (EventType varchar(80));
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
OUTPUT inserted.EventType INTO @ReturnModel
SELECT 'ReturFurnizorValidat', N'Retur la furnizor', j.Id, 1, 1
FROM fin.Journal AS j
WHERE j.CompanyId IS NULL AND j.CodeKey = N'ST' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'ReturFurnizorValidat');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM @ReturnModel AS n
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType;

DECLARE @ReturnLines TABLE (LineNumber int, Component varchar(40), Side tinyint, AccountKey varchar(40), DefaultCode nvarchar(20), CopyDimensions tinyint);
INSERT INTO @ReturnLines VALUES
    (1, 'Vat',         1, 'GoodsReceivedNotInvoiced', N'408',  0),
    (2, 'Vat',         2, 'VatPending',               N'4428', 0),
    (3, 'StockDirect', 1, 'GoodsReceivedNotInvoiced', N'408',  0),
    (4, 'StockDirect', 2, 'Stock',                    N'371',  16);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, l.LineNumber, l.Component, NULL, l.Side, l.AccountKey, a.Id, l.CopyDimensions, N'{DocumentNumber}'
FROM @ReturnLines AS l
JOIN @ReturnModel AS n ON 1 = 1
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = l.DefaultCode;

-- Confirmarea prestarii (A4 4.9): componenta Expense a NIR-ului, „6xx = 408” (cheltuiala dupa articol, pe centrul de cost al liniei; CopyDimensions ca la factura).
-- Liniile se adauga si modelelor create inainte (MIG-06), doar daca varianta standard nu are inca o linie Expense, cu numere dupa ultima linie existenta.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id) + x.Offset, 'Expense', NULL, x.Side, x.AccountKey, a.Id,
       x.CopyDimensions, N'{DocumentNumber}'
FROM (VALUES (1, 1, 'Expense', N'628', 60), (2, 2, 'GoodsReceivedNotInvoiced', N'408', 0)) AS x (Offset, Side, AccountKey, DefaultCode, CopyDimensions)
JOIN fin.PostingModel AS pm ON pm.EventType IN ('ReceptieNIRValidata', 'ReceptieNIRStornata')
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.Component = 'Expense');

-- Factura de furnizor din Achizitii (A5 4.10), componente in plus fata de modelul generic Net / Vat / Total (11_PostingModels): „GoodsReceived” = marfa trecuta prin
-- 408 (408 = 401, valoarea neta plus TVA-ul pus de NIR pe 4428); „VatReceived” = TVA-ul NIR-ului mutat pe deductibil (4426 = 4428); „ReceiptVatCancel” = TVA-ul NIR-ului
-- anulat la taxarea inversa (408 = 4428); la TVA la incasare (10) „VatReceived” trece
-- TVA-ul NIR-ului pe partener (4428 cu furnizorul = 4428 al receptiei); „VatReverse” = taxarea inversa pe o factura mixta (4426 = 4427); „StockDirect” = corectia de cost a
-- notei de reducere de pret (A5 4.11, R212), numai fara Stocuri licentiate (371 = 408; cu ele o conteaza documentul CA). Se adauga variantelor existente doar daca lipsesc.
DECLARE @InvoiceLines TABLE (Priority int, Component varchar(40), Offset int, Side tinyint, AccountKey varchar(40), DefaultCode nvarchar(20),
    CopyDimensions tinyint NOT NULL DEFAULT (0));
INSERT INTO @InvoiceLines (Priority, Component, Offset, Side, AccountKey, DefaultCode, CopyDimensions) VALUES
    (10, 'GoodsReceived',    1, 1, 'GoodsReceivedNotInvoiced', N'408', 0),
    (20, 'GoodsReceived',    1, 1, 'GoodsReceivedNotInvoiced', N'408', 0),
    (90, 'GoodsReceived',    1, 1, 'GoodsReceivedNotInvoiced', N'408', 0),
    (10, 'VatReceived',      1, 1, 'VatPending',               N'4428', 1),
    (10, 'VatReceived',      2, 2, 'VatPending',               N'4428', 0),
    (90, 'VatReceived',      1, 1, 'VatDeductible',            N'4426', 0),
    (90, 'VatReceived',      2, 2, 'VatPending',               N'4428', 0),
    (20, 'ReceiptVatCancel', 1, 1, 'GoodsReceivedNotInvoiced', N'408', 0),
    (20, 'ReceiptVatCancel', 2, 2, 'VatPending',               N'4428', 0),
    (90, 'ReceiptVatCancel', 1, 1, 'GoodsReceivedNotInvoiced', N'408', 0),
    (90, 'ReceiptVatCancel', 2, 2, 'VatPending',               N'4428', 0),
    (10, 'VatReverse',       1, 1, 'VatDeductible',            N'4426', 0),
    (10, 'VatReverse',       2, 2, 'VatCollected',             N'4427', 0),
    (90, 'VatReverse',       1, 1, 'VatDeductible',            N'4426', 0),
    (90, 'VatReverse',       2, 2, 'VatCollected',             N'4427', 0),
    (10, 'StockDirect',      1, 1, 'Stock',                    N'371', 16),
    (10, 'StockDirect',      2, 2, 'GoodsReceivedNotInvoiced', N'408', 0),
    (20, 'StockDirect',      1, 1, 'Stock',                    N'371', 16),
    (20, 'StockDirect',      2, 2, 'GoodsReceivedNotInvoiced', N'408', 0),
    (90, 'StockDirect',      1, 1, 'Stock',                    N'371', 16),
    (90, 'StockDirect',      2, 2, 'GoodsReceivedNotInvoiced', N'408', 0);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id) + x.LineOrder, x.Component, NULL, x.Side, x.AccountKey, a.Id, x.CopyDimensions,
       N'{DocumentNumber}'
FROM (SELECT il.*, ROW_NUMBER() OVER (PARTITION BY il.Priority ORDER BY il.Component, il.Offset) AS LineOrder FROM @InvoiceLines AS il) AS x
JOIN fin.PostingModel AS pm ON pm.EventType = 'FacturaFurnizorValidata'
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = x.Priority
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.Component = x.Component);


-- Diferenta acceptata pe factura de furnizor (A5 4.4; DiferentaFacturaFurnizorAcceptata): cantitatea facturata in plus, fara nota de credit, pe cheltuiala
-- („6xx = 408”, componenta Expense, cheltuiala dupa articol, pe centrul de cost al liniei) si, fara Stocuri licentiate, diferenta de pret pe marfa („371 = 408”,
-- componenta StockDirect); cu Stocurile, diferenta de pret o conteaza documentul CA (CostStocAjustat). Jurnalul facturilor de furnizor.
DECLARE @DifferenceModel TABLE (EventType varchar(80));
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
OUTPUT inserted.EventType INTO @DifferenceModel
SELECT 'DiferentaFacturaFurnizorAcceptata', N'Diferență acceptată pe factura de furnizor', pm.JournalId, 1, 1
FROM fin.PostingModel AS pm
WHERE pm.EventType = 'FacturaFurnizorValidata' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = 'DiferentaFacturaFurnizorAcceptata');

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM @DifferenceModel AS n
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType;

DECLARE @DifferenceLines TABLE (LineNumber int, Component varchar(40), Side tinyint, AccountKey varchar(40), DefaultCode nvarchar(20), CopyDimensions tinyint);
INSERT INTO @DifferenceLines VALUES
    (1, 'Expense',     1, 'Expense',                  N'628', 60),
    (2, 'Expense',     2, 'GoodsReceivedNotInvoiced', N'408', 0),
    (3, 'StockDirect', 1, 'Stock',                    N'371', 16),
    (4, 'StockDirect', 2, 'GoodsReceivedNotInvoiced', N'408', 0);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, l.LineNumber, l.Component, NULL, l.Side, l.AccountKey, a.Id, l.CopyDimensions, N'{DocumentNumber}'
FROM @DifferenceLines AS l
JOIN @DifferenceModel AS n ON 1 = 1
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = l.DefaultCode;

-- Avansul si reducerea comerciala pe factura de furnizor (A5 4.9, 4.11): „Advance” = avansul facturat (409 = 401) si regularizarea lui cu minus pe factura finala;
-- „Rebate” = nota de credit fara legatura pe livrari (FS-MAN), „401 = 609”. Cheia PurchaseDiscount (609) e noua. Se adauga variantelor existente doar daca lipsesc.
MERGE fin.AccountKey AS target
USING (VALUES ('PurchaseDiscount', N'Reduceri comerciale primite (609)', N'Override → implicit')) AS source (Code, Name, Chain)
ON target.Code = source.Code
WHEN MATCHED AND (target.Name <> source.Name OR target.Chain <> source.Chain) THEN UPDATE SET Name = source.Name, Chain = source.Chain
WHEN NOT MATCHED BY TARGET THEN INSERT (Code, Name, Chain) VALUES (source.Code, source.Name, source.Chain);

-- Rolul implicit SupplierAdvance trimitea la 409, cont sintetic cu analitice (nu primeste note): avansul pentru bunuri merge pe 4091 (clientul il poate schimba).
UPDATE r SET AccountId = a4091.Id
FROM fin.GlAccountRoleAssignment AS r
JOIN fin.GlAccount AS a409 ON a409.Id = r.AccountId AND a409.ChartId = @Chart AND a409.Code = N'409'
JOIN fin.GlAccount AS a4091 ON a4091.ChartId = @Chart AND a4091.Code = N'4091'
WHERE r.CompanyId IS NULL AND r.Role = 'SupplierAdvance';

DECLARE @AdvanceLines TABLE (Priority int, Component varchar(40), Side tinyint, AccountKey varchar(40), DefaultCode nvarchar(20), CopyDimensions tinyint);
INSERT INTO @AdvanceLines VALUES
    (10, 'Advance', 1, 'SupplierAdvance',  N'4091', 1),
    (20, 'Advance', 1, 'SupplierAdvance',  N'4091', 1),
    (90, 'Advance', 1, 'SupplierAdvance',  N'4091', 1),
    (10, 'Rebate',  2, 'PurchaseDiscount', N'609', 60),
    (20, 'Rebate',  2, 'PurchaseDiscount', N'609', 60),
    (90, 'Rebate',  2, 'PurchaseDiscount', N'609', 60);

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id)
              + ROW_NUMBER() OVER (PARTITION BY pv.Id ORDER BY x.Component), x.Component, NULL, x.Side, x.AccountKey, a.Id, x.CopyDimensions, N'{DocumentNumber}'
FROM @AdvanceLines AS x
JOIN fin.PostingModel AS pm ON pm.EventType = 'FacturaFurnizorValidata'
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = x.Priority
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.Component = x.Component);
