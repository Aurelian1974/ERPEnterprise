-- Modelele de contare ale importului (02.04 Achizitii A6 4.2, 4.4; 02.02 C2 3.3; MIG-06). DVI-ul (DVIValidat, DVIStornat cu semn opus): taxele vamale, antidumpingul si
-- acciza „408 = 446” (componenta CustomsDuty), TVA-ul de import platit in vama „4426 = 446” (CustomsVat) sau cu certificat de amanare „4426 = 4427”
-- (CustomsVatDeferred). Cheile noi CustomsDuty si CustomsVat (precizarea A6 la C2 3.3) au implicit 446; clientul le poate trimite pe analitice. NIR-ul de import
-- inchide diferenta de curs dintre marfa la cursul vamal si factura: „408 = 765” (ImportFxGain) sau „665 = 408” (ImportFxLoss). Jurnalul facturilor de furnizor.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Chart int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

MERGE fin.AccountKey AS target
USING (VALUES ('CustomsDuty', N'Taxe vamale de plătit (446)', N'Override → implicit'),
              ('CustomsVat',  N'TVA de plătit în vamă (446)', N'Override → implicit')) AS source (Code, Name, Chain)
ON target.Code = source.Code
WHEN MATCHED AND (target.Name <> source.Name OR target.Chain <> source.Chain) THEN UPDATE SET Name = source.Name, Chain = source.Chain
WHEN NOT MATCHED BY TARGET THEN INSERT (Code, Name, Chain) VALUES (source.Code, source.Name, source.Chain);

DECLARE @New TABLE (EventType varchar(80));
INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
OUTPUT inserted.EventType INTO @New
SELECT t.EventType, t.Name, pm.JournalId, 1, 1
FROM (VALUES ('DVIValidat', N'Declarație vamală de import (DVI)'), ('DVIStornat', N'Stornare DVI')) AS t (EventType, Name)
CROSS JOIN fin.PostingModel AS pm
WHERE pm.EventType = 'FacturaFurnizorValidata' AND NOT EXISTS (SELECT 1 FROM fin.PostingModel AS x WHERE x.EventType = t.EventType);

INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, ValidFrom, CreatedBy)
SELECT pm.Id, 90, N'Standard', NULL, NULL, '20000101', 1
FROM @New AS n
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType;

DECLARE @Lines TABLE (LineNumber int, Component varchar(40), Side tinyint, AccountKey varchar(40), DefaultCode nvarchar(20));
INSERT INTO @Lines VALUES
    (1, 'CustomsDuty',        1, 'GoodsReceivedNotInvoiced', N'408'),
    (2, 'CustomsDuty',        2, 'CustomsDuty',              N'446'),
    (3, 'CustomsVat',         1, 'VatDeductible',            N'4426'),
    (4, 'CustomsVat',         2, 'CustomsVat',               N'446'),
    (5, 'CustomsVatDeferred', 1, 'VatDeductible',            N'4426'),
    (6, 'CustomsVatDeferred', 2, 'VatCollected',             N'4427');

INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, l.LineNumber, l.Component, NULL, l.Side, l.AccountKey, a.Id, 0, N'{DocumentNumber}'
FROM @Lines AS l
JOIN @New AS n ON 1 = 1
JOIN fin.PostingModel AS pm ON pm.EventType = n.EventType
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = l.DefaultCode;

-- Diferenta de curs a NIR-ului de import, adaugata modelelor NIR-ului doar daca lipseste.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id) + x.Offset, x.Component, NULL, x.Side, x.AccountKey, a.Id, 0,
       N'{DocumentNumber}'
FROM (VALUES (1, 'ImportFxGain', 1, 'GoodsReceivedNotInvoiced', N'408'), (2, 'ImportFxGain', 2, 'FxGain', N'765'),
             (3, 'ImportFxLoss', 1, 'FxLoss', N'665'), (4, 'ImportFxLoss', 2, 'GoodsReceivedNotInvoiced', N'408')) AS x (Offset, Component, Side, AccountKey, DefaultCode)
JOIN fin.PostingModel AS pm ON pm.EventType IN ('ReceptieNIRValidata', 'ReceptieNIRStornata')
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority = 90
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = x.DefaultCode
WHERE NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.Component = x.Component);

-- Taxele vamale refacturate de comisionar pe factura lui (A6 4.3, decizia 6; felul de linie 6): componenta CustomsReinvoiced pe debit 446 (cheia CustomsDuty),
-- iar 401 il da componenta Total; datoria fata de vama trece la comisionar, fara TVA si fara cost nou. Adaugata variantelor facturii doar daca lipseste.
INSERT INTO fin.PostingModelLine (VariantId, LineNumber, Component, FilterOperationTypeCode, Side, AccountKey, DefaultAccountId, CopyDimensions, DescriptionTemplate)
SELECT pv.Id, (SELECT ISNULL(MAX(l.LineNumber), 0) FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id) + 1, 'CustomsReinvoiced', NULL, 1, 'CustomsDuty', a.Id, 0,
       N'{DocumentNumber} taxe vamale refacturate'
FROM fin.PostingModel AS pm
JOIN fin.PostingModelVariant AS pv ON pv.ModelId = pm.Id AND pv.Priority IN (10, 20, 90)
LEFT JOIN fin.GlAccount AS a ON a.ChartId = @Chart AND a.Code = N'446'
WHERE pm.EventType = 'FacturaFurnizorValidata'
  AND NOT EXISTS (SELECT 1 FROM fin.PostingModelLine AS l WHERE l.VariantId = pv.Id AND l.Component = 'CustomsReinvoiced');
