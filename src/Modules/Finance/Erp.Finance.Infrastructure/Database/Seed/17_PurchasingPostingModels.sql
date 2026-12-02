-- Modelul de contare al recepției de la furnizor (02.04 Achiziții, A4 4.7; 02.02, C2 3.2, 3.3; MIG-06). Mișcarea de stoc a NIR-ului își trimite singură „371 = 408”
-- (MiscareStocValidata, 16_InventoryPostingModels, contrapartida 408 pentru RECEIPT_PURCHASE); NIR-ul trimite doar TVA-ul de cumpărare al cantității nefacturate,
-- „4428 = 408” (componenta Vat), și, fără modulul Stocuri licențiat, valoarea mărfii, „371 = 408” (componenta StockDirect). Liniile 4428 și 408 nu poartă gestiunea
-- (CopyDimensions = 0), ca să nu intre în concordanța stocului pe gestiune (371 − 378 − 4428); concordanța lui 408 e a Achizițiilor (IReceivedNotInvoiced, zona 5).
-- NIR-ul de stornare (A4 4.10, ReceptieNIRStornata) trimite aceleași componente cu semn opus și are același model. Un model se creează doar dacă tipul lui de eveniment nu are încă model (clientul îl poate schimba din ecran). Cheile 371, 408 și 4428 sunt deja definite (Stock,
-- GoodsReceivedNotInvoiced, VatPending). CopyDimensions: 16 gestiune.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Chart int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

DECLARE @New TABLE (EventType varchar(80));

INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
OUTPUT inserted.EventType INTO @New
SELECT t.EventType, t.Name, j.Id, 1, 1
FROM (VALUES ('ReceptieNIRValidata', N'Recepție de la furnizor (NIR)'), ('ReceptieNIRStornata', N'Stornare recepție (NIR de stornare)')) AS t (EventType, Name)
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
JOIN @New AS n ON 1 = 1
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = l.DefaultCode;
