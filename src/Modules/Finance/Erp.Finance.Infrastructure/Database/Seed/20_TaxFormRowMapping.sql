-- Versiunile formularelor si maparea randurilor D300 (02.02, C4 3.2; MIG-06), livrate cu produsul. Numerele de rand si spatiul de nume se
-- confirma pe XSD-ul ANAF al versiunii (RAMAS 4); o versiune noua a formularului vine ca rand nou aici, cu ValidTo pe cea veche.
-- OperationTypeCode: tipul de operatiune al registrului sau un rand calculat (TOTAL, CARRIED, PRORATA, ADJUST); Column: coloana randului calculat;
-- FormField: 1 baza (R{rand}_1), 2 taxa (R{rand}_2).
SET NOCOUNT ON;

MERGE fin.TaxFormVersion AS target
USING (VALUES ('D300', '11', '2017-01-01', NULL, N'mfp:anaf:dgti:d300:declaratie:v11')) AS source (FormCode, Version, ValidFrom, ValidTo, XmlNamespace)
ON target.FormCode = source.FormCode AND target.Version = source.Version
WHEN MATCHED AND (target.ValidFrom <> source.ValidFrom OR ISNULL(target.ValidTo, '9999-12-31') <> ISNULL(source.ValidTo, '9999-12-31')
    OR ISNULL(target.XmlNamespace, N'') <> ISNULL(source.XmlNamespace, N'')) THEN
    UPDATE SET ValidFrom = source.ValidFrom, ValidTo = source.ValidTo, XmlNamespace = source.XmlNamespace
WHEN NOT MATCHED BY TARGET THEN INSERT (FormCode, Version, ValidFrom, ValidTo, XmlNamespace)
    VALUES (source.FormCode, source.Version, source.ValidFrom, source.ValidTo, source.XmlNamespace);

DECLARE @D300v11 int = (SELECT Id FROM fin.TaxFormVersion WHERE FormCode = 'D300' AND Version = '11');
DECLARE @Rows TABLE (OperationTypeCode varchar(30), RowCode varchar(10));
-- Tipurile de operatiuni: baza pe campul 1, taxa pe campul 2 (taxarea inversa la achizitii: un rand colectat si unul deductibil).
-- Importul (R211, dupa instructiunile OPANAF 174/2026, anexa 2): cu certificat de amanare pe randurile 7 si 22 (22 repeta randul 7, deci si serviciile
-- intracomunitare sunt pe amandoua), cu TVA platit in vama pe randul cotei, scutit pe randul achizitiilor scutite, numai cu baza. Factura furnizorului extern
-- (A-IMP) nu are rand: baza importului e cea din declaratia vamala, cu taxele ei, iar cu factura alaturi s-ar declara de doua ori.
INSERT INTO @Rows VALUES
    ('L-IC', '1'), ('L-O', '3'), ('A-IC-B', '5'), ('A-IC-S', '7'), ('L-S21', '9'), ('L-S19', '9'), ('L-S11', '10'), ('L-S9', '10'), ('L-S5', '11'),
    ('A-AE', '12'), ('L-AE', '13'), ('L-EXP', '14'), ('L-Z', '14'), ('L-E', '15'), ('L-REG', '16'),
    ('A-IC-B', '20'), ('A-IC-S', '22'), ('A-S21', '24'), ('A-S19', '24'), ('A-S11', '25'), ('A-S9', '25'), ('A-S5', '26'), ('A-AE', '27'),
    ('A-REG', '29'), ('A-NOD', '30'),
    ('A-IMP-AM', '7'), ('A-IMP-AM', '22'), ('A-IMP-S21', '24'), ('A-IMP-S19', '24'), ('A-IMP-S11', '25'), ('A-IMP-S9', '25'), ('A-IMP-S5', '26'), ('A-IMP-E', '30');

DECLARE @Source TABLE (OperationTypeCode varchar(30), RowCode varchar(10), [Column] varchar(20), FormField tinyint);
-- Achizitia fara drept de deducere (A-NOD) are numai baza: randul achizitiilor scutite sau neimpozabile nu are camp de taxa in schema ANAF, iar TVA-ul
-- nededus al facturii (furnizor inactiv, R209) ramane in jurnalul de cumparari.
INSERT INTO @Source SELECT OperationTypeCode, RowCode, 'BASE', 1 FROM @Rows
    UNION ALL SELECT OperationTypeCode, RowCode, 'VAT', 2 FROM @Rows WHERE OperationTypeCode NOT IN ('A-NOD', 'A-IMP-E');
-- Randurile calculate: totalurile, ajustarea dupa pro-rata, soldul de rambursat reportat din decontul anterior, de plata si de rambursat;
-- regularizarile introduse manual, cu motiv (ADJUST, C4.2b), pe randurile regularizarilor.
INSERT INTO @Source VALUES
    ('ADJUST', '16', 'COLLECTED', 2), ('ADJUST', '29', 'DEDUCTIBLE', 2),
    ('TOTAL', '17', 'COLLECTED', 2), ('TOTAL', '31', 'DEDUCTIBLE', 2), ('PRORATA', '32', 'VAT', 2), ('CARRIED', '42', 'VAT', 2),
    ('TOTAL', '40', 'DUE', 2), ('TOTAL', '41', 'REFUND', 2);

MERGE fin.TaxFormRowMapping AS target
USING (SELECT @D300v11 AS FormVersionId, OperationTypeCode, RowCode, [Column], FormField FROM @Source) AS source
ON target.FormVersionId = source.FormVersionId AND target.OperationTypeCode = source.OperationTypeCode AND target.RowCode = source.RowCode
    AND target.[Column] = source.[Column]
WHEN MATCHED AND target.FormField <> source.FormField THEN UPDATE SET FormField = source.FormField
WHEN NOT MATCHED BY TARGET THEN INSERT (FormVersionId, OperationTypeCode, RowCode, [Column], FormField)
    VALUES (source.FormVersionId, source.OperationTypeCode, source.RowCode, source.[Column], source.FormField)
WHEN NOT MATCHED BY SOURCE AND target.FormVersionId = @D300v11 THEN DELETE;
